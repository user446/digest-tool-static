using System.Text.Json;
using DigestTool.Core;
using DigestTool.Core.Networking;

namespace DigestTool.Intelligence;

internal static class OpenRouterFailure
{
    public static async Task<IntegrationException> ReadAsync(
        HttpResponseMessage response,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var code = (int)response.StatusCode;
        var deadline = ProviderHttp.RetryDeadline(response, now);
        if (code != 429)
        {
            return ProviderHttp.StatusFailure(code, now, deadline);
        }

        var error = await ReadErrorAsync(response, cancellationToken);
        var cause = Classify(error);
        if (Counter(response, "Limit") is { } limit && Counter(response, "Remaining") is { } remaining)
        {
            cause += $" · {remaining} of {limit} requests left in this window";
        }

        return RateLimit(cause, now, deadline);
    }

    public static void Check(JsonElement error, DateTimeOffset now)
    {
        if (error.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return;
        }

        if (!int.TryParse(error.Field("code").ToString(), out var code))
        {
            throw IntegrationException.Invalid("Provider reported an error");
        }

        throw code == 429
            ? RateLimit(Classify(error), now, null)
            : ProviderHttp.StatusFailure(code, now);
    }

    private static IntegrationException RateLimit(string cause, DateTimeOffset now, DateTimeOffset? deadline)
    {
        var timing = deadline.HasValue ? "server retry time" : "no server retry time, local 60-second pause";
        return new(ConnectionState.RateLimited, deadline ?? now.AddMinutes(1), $"429 {cause} · {timing}");
    }

    private static string Classify(JsonElement error)
    {
        var metadata = error.Field("metadata");
        var message = error.String("message");
        if (metadata.Field("provider_code").ValueKind is JsonValueKind.Number or JsonValueKind.String ||
            metadata.String("provider_name").Length > 0 ||
            message.Equals("Provider returned error", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("upstream", StringComparison.OrdinalIgnoreCase))
        {
            return "Upstream provider is rate-limited or at capacity";
        }

        if (message.Contains("per-day", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("daily limit", StringComparison.OrdinalIgnoreCase))
        {
            return "Daily request limit reached";
        }

        if (message.Contains("per-minute", StringComparison.OrdinalIgnoreCase))
        {
            return "Per-minute request limit reached";
        }

        return "Request throttled, origin unspecified";
    }

    private static async Task<JsonElement> ReadErrorAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        try
        {
            var bytes = await ProviderHttp.ReadLimitedAsync(response.Content, 32_768, cancellationToken);
            using var document = JsonDocument.Parse(bytes);
            return document.RootElement.Field("error").Clone();
        }
        catch (Exception exception) when (exception is JsonException or IOException or HttpRequestException or IntegrationException)
        {
            return default;
        }
    }

    private static int? Counter(HttpResponseMessage response, string name)
    {
        if (response.Headers.TryGetValues("X-RateLimit-" + name, out var values) &&
            int.TryParse(values.FirstOrDefault(), out var value) && value >= 0)
        {
            return value;
        }

        return null;
    }
}
