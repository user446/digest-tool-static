using System.Collections.Concurrent;
using System.Net;
using System.Text;
using DigestTool.Core;
using DigestTool.Core.Networking;

namespace DigestTool.Sources.Web;

public sealed class PublicWebClient(TimeProvider clock, Action<string>? log = null) : IDisposable
{
    private readonly WebTransport _transport = new(clock, log);
    private readonly ConcurrentDictionary<string, CachedRobots> _robots = new(StringComparer.OrdinalIgnoreCase);

    public async Task<WebDocument> ReadAsync(
        string url,
        CancellationToken cancellationToken,
        bool restrictToHost = false)
    {
        if (!PublicWebAddress.TryParse(url, out var uri))
        {
            throw new IntegrationException(ConnectionState.Rejected);
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(25));
        try
        {
            return await ReadDocumentAsync(uri, restrictToHost, deadline.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new IntegrationException(ConnectionState.Unavailable, reason: "Web request timed out");
        }
    }

    private async Task<WebDocument> ReadDocumentAsync(
        Uri uri,
        bool restrictToHost,
        CancellationToken cancellationToken)
    {
        for (var redirects = 0; redirects <= 3; redirects++)
        {
            var robots = await RulesAsync(uri, restrictToHost, cancellationToken);
            if (!robots.Allows(uri.PathAndQuery))
            {
                throw new IntegrationException(ConnectionState.Rejected, reason: "Disallowed by robots.txt");
            }

            using var response = await _transport.SendAsync(uri, cancellationToken, robots.CrawlDelay);
            if (IsRedirect(response))
            {
                uri = Follow(uri, response, restrictToHost);
                continue;
            }

            ProviderHttp.RequireSuccess(response, clock.GetUtcNow());
            var type = response.Content.Headers.ContentType?.MediaType;
            if (type is not (null or "text/html" or "application/xhtml+xml" or "application/xml" or
                "text/xml" or "application/rss+xml" or "application/atom+xml" or "text/plain"))
            {
                throw new IntegrationException(ConnectionState.Unavailable);
            }

            try
            {
                var bytes = await ProviderHttp.ReadLimitedAsync(response.Content, 1_500_000, cancellationToken);
                return new(uri, Decode(bytes, response.Content.Headers.ContentType?.CharSet));
            }
            catch (Exception exception) when (ProviderHttp.IsConnectionError(exception, cancellationToken))
            {
                throw ProviderHttp.Failure(exception);
            }
        }

        throw new IntegrationException(ConnectionState.Unavailable);
    }

    private async Task<RobotsRules> RulesAsync(
        Uri address,
        bool restrictToHost,
        CancellationToken cancellationToken)
    {
        var key = address.GetLeftPart(UriPartial.Authority);
        if (_robots.TryGetValue(key, out var cached) && cached.ExpiresAt > clock.GetUtcNow())
        {
            return cached.Rules;
        }

        var uri = new Uri(key + "/robots.txt");
        for (var redirects = 0; redirects <= 3; redirects++)
        {
            using var response = await _transport.SendAsync(uri, cancellationToken);
            if (IsRedirect(response))
            {
                uri = Follow(uri, response, restrictToHost);
                continue;
            }

            var rules = await ReadRulesAsync(response, cancellationToken);
            _robots[key] = new(rules, clock.GetUtcNow().AddHours(6));
            return rules;
        }

        throw new IntegrationException(ConnectionState.Unavailable);
    }

    private async Task<RobotsRules> ReadRulesAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
        {
            return RobotsRules.Allow;
        }
        ProviderHttp.RequireSuccess(response, clock.GetUtcNow());
        try
        {
            var bytes = await ProviderHttp.ReadLimitedAsync(response.Content, 256_000, cancellationToken);
            return RobotsRules.Parse(Encoding.UTF8.GetString(bytes));
        }
        catch (Exception exception) when (ProviderHttp.IsConnectionError(exception, cancellationToken))
        {
            throw ProviderHttp.Failure(exception);
        }
    }

    private static Uri Follow(Uri from, HttpResponseMessage response, bool restrictToHost)
    {
        if (response.Headers.Location is { } location && Uri.TryCreate(from, location, out var candidate) &&
            PublicWebAddress.TryParse(candidate.AbsoluteUri, out var target) &&
            (!restrictToHost || target.IdnHost == from.IdnHost) &&
            (from.Scheme == "http" || target.Scheme == "https"))
        {
            return target;
        }

        throw new IntegrationException(ConnectionState.Rejected);
    }

    private static bool IsRedirect(HttpResponseMessage response)
    {
        return (int)response.StatusCode is 301 or 302 or 303 or 307 or 308;
    }

    private static string Decode(byte[] bytes, string? charset)
    {
        try
        {
            return (charset is null ? Encoding.UTF8 : Encoding.GetEncoding(charset.Trim('"'))).GetString(bytes);
        }
        catch (ArgumentException)
        {
            return Encoding.UTF8.GetString(bytes);
        }
    }

    public void Dispose()
    {
        _transport.Dispose();
    }

    private sealed record CachedRobots(RobotsRules Rules, DateTimeOffset ExpiresAt);
}

public sealed record WebDocument(Uri Address, string Text);
