using System.Net;
using DigestTool.Core;
using DigestTool.Core.Networking;

namespace DigestTool.Sources.Web;

internal sealed class WebTransport(TimeProvider clock, Action<string>? log) : IDisposable
{
    private readonly HttpClient _http = new(new CommunicationHandler(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        ConnectTimeout = TimeSpan.FromSeconds(8),
        AutomaticDecompression = DecompressionMethods.All,
        ConnectCallback = PublicConnection.OpenAsync
    }, log)) { Timeout = TimeSpan.FromSeconds(20) };

    private readonly Dictionary<string, DateTimeOffset> _blockedHosts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTimeOffset> _lastRequests = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _webRequests = new(1, 1);
    private DateTimeOffset _nextRequest;

    public async Task<HttpResponseMessage> SendAsync(
        Uri uri,
        CancellationToken cancellationToken,
        TimeSpan crawlDelay = default)
    {
        await _webRequests.WaitAsync(cancellationToken);
        try
        {
            await WaitForHostAsync(uri, crawlDelay, cancellationToken);
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd(SourceSupport.UserAgent);
            var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            return CheckPacing(uri, response);
        }
        catch (Exception exception) when (ProviderHttp.IsConnectionError(exception, cancellationToken))
        {
            throw ProviderHttp.Failure(exception);
        }
        finally
        {
            _webRequests.Release();
        }
    }

    private async Task WaitForHostAsync(Uri uri, TimeSpan crawlDelay, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        if (_blockedHosts.TryGetValue(uri.IdnHost, out var retryAt) && retryAt > now)
        {
            throw new IntegrationException(ConnectionState.RateLimited, retryAt);
        }

        var next = _nextRequest;
        if (_lastRequests.TryGetValue(uri.IdnHost, out var last) && last + crawlDelay > next)
        {
            next = last + crawlDelay;
        }

        var wait = next - now;
        if (wait > TimeSpan.FromSeconds(12))
        {
            throw new IntegrationException(ConnectionState.RateLimited, next);
        }

        if (wait > TimeSpan.Zero)
        {
            await Task.Delay(wait, cancellationToken);
        }

        var sentAt = clock.GetUtcNow();
        _lastRequests[uri.IdnHost] = sentAt;
        _nextRequest = sentAt.AddSeconds(1);
    }

    private HttpResponseMessage CheckPacing(Uri uri, HttpResponseMessage response)
    {
        if (response.StatusCode is not (HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests) &&
            (response.IsSuccessStatusCode || response.Headers.RetryAfter is null))
        {
            return response;
        }

        using (response)
        {
            try
            {
                ProviderHttp.RequireSuccess(response, clock.GetUtcNow());
            }
            catch (IntegrationException exception)
            {
                var until = exception.RetryAt ?? clock.GetUtcNow().AddHours(1);
                _blockedHosts[uri.IdnHost] = until;
                throw new IntegrationException(exception.State, until, exception.Message);
            }
        }

        throw new IntegrationException(ConnectionState.Unavailable);
    }

    public void Dispose()
    {
        _http.Dispose();
        _webRequests.Dispose();
    }
}
