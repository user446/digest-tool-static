using System.Text.Json;

namespace DigestTool.Core.Networking;

public sealed class ProviderHttp(HttpClient client, TimeProvider clock)
{
    public async Task<JsonDocument> ReadJsonAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken,
        Func<HttpResponseMessage, DateTimeOffset, CancellationToken, Task<IntegrationException>>? readFailure = null)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(client.Timeout);
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            var now = clock.GetUtcNow();
            if (!response.IsSuccessStatusCode && readFailure != null)
            {
                throw await readFailure(response, now, deadline.Token);
            }

            RequireSuccess(response, now);
            var bytes = await ReadLimitedAsync(response.Content, 2_000_000, deadline.Token);
            return JsonDocument.Parse(bytes);
        }
        catch (Exception exception) when (IsConnectionError(exception, cancellationToken))
        {
            throw Failure(exception);
        }
    }

    public static IntegrationException Failure(Exception exception)
    {
        var reason = exception switch
        {
            OperationCanceledException => "Request timed out",
            HttpRequestException http => http.HttpRequestError.ToString(),
            JsonException => "Invalid JSON response",
            _ => "Could not read response"
        };
        return new(ConnectionState.Unavailable, reason: reason);
    }

    public static void RequireSuccess(HttpResponseMessage response, DateTimeOffset now)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        throw StatusFailure((int)response.StatusCode, now, RetryDeadline(response, now));
    }

    public static DateTimeOffset? RetryDeadline(HttpResponseMessage response, DateTimeOffset now)
    {
        var retry = response.Headers.RetryAfter;
        var until = retry?.Delta is { } delay ? now + delay : retry?.Date;
        foreach (var name in new[] { "x-rate-limit-reset", "x-ratelimit-reset" })
        {
            if (response.Headers.TryGetValues(name, out var values) &&
                long.TryParse(values.FirstOrDefault(), out var number) && number > 0)
            {
                var reset = ResetTime(now, number);
                if (reset > now && (until == null || reset > until))
                {
                    until = reset;
                }
            }
        }

        return until > now ? until : null;
    }

    private static DateTimeOffset? ResetTime(DateTimeOffset now, long value)
    {
        return value switch
        {
            <= 86400 => now.AddSeconds(value),
            >= 1_000_000_000 and < 10_000_000_000 => DateTimeOffset.FromUnixTimeSeconds(value),
            >= 1_000_000_000_000 and < 10_000_000_000_000 => DateTimeOffset.FromUnixTimeMilliseconds(value),
            _ => null
        };
    }

    public static IntegrationException StatusFailure(int code, DateTimeOffset now, DateTimeOffset? until = null)
    {
        var state = code switch
        {
            429 => ConnectionState.RateLimited,
            400 or 401 or 402 or 403 => ConnectionState.Rejected,
            _ => ConnectionState.Unavailable
        };
        var reason = code switch
        {
            400 => "Invalid request",
            401 => "Authentication failed",
            402 => "Insufficient credits or spending limit",
            403 => "Access denied",
            404 => "Resource or model unavailable",
            429 => "Rate limit or quota reached",
            >= 500 => "Provider failure",
            _ => "Request failed"
        };
        if (code == 429 && (until == null || until <= now))
        {
            until = now.AddHours(1);
        }

        return new(state, until, $"{code} {reason}");
    }

    public static async Task<byte[]> ReadLimitedAsync(
        HttpContent content,
        int byteLimit,
        CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength > byteLimit)
        {
            throw new IntegrationException(ConnectionState.Unavailable, reason: "Response too large");
        }

        await using var input = await content.ReadAsStreamAsync(cancellationToken);
        using var output = new MemoryStream();
        var buffer = new byte[16384];
        while (true)
        {
            var read = await input.ReadAsync(buffer, cancellationToken);
            if (read == 0)
            {
                return output.ToArray();
            }

            if (output.Length + read > byteLimit)
            {
                throw new IntegrationException(ConnectionState.Unavailable, reason: "Response too large");
            }
            output.Write(buffer, 0, read);
        }
    }

    public static bool IsConnectionError(Exception exception, CancellationToken cancellationToken)
    {
        return exception is HttpRequestException or IOException or JsonException or InvalidOperationException ||
            exception is OperationCanceledException && !cancellationToken.IsCancellationRequested;
    }

    public static string Query(params (string Name, string Value)[] arguments)
    {
        return string.Join("&", arguments.Select(argument =>
            Uri.EscapeDataString(argument.Name) + "=" + Uri.EscapeDataString(argument.Value)));
    }
}
