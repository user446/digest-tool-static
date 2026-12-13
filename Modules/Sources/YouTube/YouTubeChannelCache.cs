using System.Text.Json;
using DigestTool.Core;
using DigestTool.Core.Networking;

namespace DigestTool.Sources.YouTube;

internal sealed class YouTubeChannelCache(ProviderHttp http)
{
    private readonly Dictionary<string, CachedChannel> _cache = new(StringComparer.OrdinalIgnoreCase);

    public async Task<Dictionary<string, string>> ResolveAsync(
        SourceContext context,
        string key,
        CancellationToken cancellationToken)
    {
        var handles = context.Settings.IgnoreRules
            .Where(rule => rule.Field == IgnoreField.Account && rule.Source is null or SourceKind.YouTube)
            .Select(rule => rule.Pattern.Trim().TrimStart('@'))
            .Where(handle => handle.Length > 0 && !IsChannelId(handle))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(12);
        var channels = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var handle in handles)
        {
            var channel = await ResolveHandleAsync(handle, key, context.Now, cancellationToken);
            if (channel.Id.Length > 0)
            {
                channels[channel.Id] = handle;
            }
        }

        return channels;
    }

    private async Task<CachedChannel> ResolveHandleAsync(
        string handle,
        string key,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (_cache.TryGetValue(handle, out var cached) && cached.ExpiresAt > now)
        {
            return cached;
        }

        using var response = await YouTubeSource.RequestAsync(http, "channels", key, cancellationToken,
            ("part", "id"), ("forHandle", handle), ("fields", "items/id"));
        var items = response.RootElement.Field("items");
        if (items.ValueKind is not (JsonValueKind.Array or JsonValueKind.Undefined))
        {
            throw new IntegrationException(ConnectionState.Unavailable);
        }

        var id = items.List().FirstOrDefault().String("id");
        var channel = new CachedChannel(id, now.AddDays(id.Length == 0 ? 1 : 7));
        _cache[handle] = channel;
        return channel;
    }

    private static bool IsChannelId(string value)
    {
        return value.Length == 24 && value.StartsWith("UC", StringComparison.Ordinal);
    }

    private sealed record CachedChannel(string Id, DateTimeOffset ExpiresAt);
}
