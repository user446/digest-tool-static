using System.Diagnostics;

namespace DigestTool.Core.Networking;

public sealed class CommunicationHandler(HttpMessageHandler inner, Action<string>? log) : DelegatingHandler(inner)
{
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        if (log == null)
        {
            return await base.SendAsync(request, cancellationToken);
        }

        var label = $"{request.Method} {request.RequestUri?.IdnHost}";
        var start = Stopwatch.GetTimestamp();
        log($"[HTTP] {label} · sending");
        try
        {
            var response = await base.SendAsync(request, cancellationToken);
            log($"[HTTP] {label} · {(int)response.StatusCode} {response.StatusCode} · {Elapsed(start)}");
            return response;
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or IOException)
        {
            var reason = error switch
            {
                HttpRequestException http => http.HttpRequestError.ToString(),
                OperationCanceledException => "cancelled or timed out",
                _ => "connection failed"
            };
            log($"[HTTP] {label} · {reason} · {Elapsed(start)}");
            throw;
        }
    }

    private static string Elapsed(long start)
    {
        return $"{Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms";
    }
}
