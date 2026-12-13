using System.Globalization;
using System.Net;
using System.Text.Json;
using DigestTool.Core;
using DigestTool.Core.Networking;

namespace DigestTool.Sources.YouTube;

public sealed class YouTubeSource(ProviderHttp http, Func<string?> accessKey) : IContentSource
{
    private const string BaseUrl = "https://www.googleapis.com/youtube/v3/";
    private const string SearchFields = "nextPageToken,items(id/videoId,snippet(publishedAt,channelId,title,description,channelTitle))";
    private readonly YouTubeChannelCache _channels = new(http);
    public SourceKind Kind => SourceKind.YouTube;

    public async Task<SourceResult> CollectAsync(
        SourceContext context,
        CancellationToken cancellationToken)
    {
        var terms = SourceSupport.SearchTerms(context.Settings);
        if (terms.Length == 0)
        {
            throw new IntegrationException(ConnectionState.SetupRequired);
        }

        var key = SourceSupport.Required(accessKey());
        var query = string.Join('|', terms.Select(term => $"\"{term.Replace("|", " ")}\""));
        var videos = new List<JsonElement>();
        IntegrationException? incomplete = null;
        try
        {
            await SearchAsync(context, key, query, videos, cancellationToken);
        }
        catch (IntegrationException exception) when (videos.Count > 0 && exception.RetryAt is null)
        {
            incomplete = exception;
        }

        var handles = videos.Count == 0
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : await _channels.ResolveAsync(context, key, cancellationToken);
        var items = ReadItems(videos, context.Now, handles);
        var removed = new List<string>();
        if (incomplete is null)
        {
            try
            {
                await CheckTrackedAsync(key, context, items, removed, cancellationToken);
            }
            catch (IntegrationException exception) when (items.Count > 0)
            {
                incomplete = exception;
            }
        }

        return new(incomplete is null ? SourceState.Checked : SourceState.Partial, items, removed, incomplete?.RetryAt, incomplete?.Message);
    }

    private async Task SearchAsync(
        SourceContext context,
        string key,
        string query,
        List<JsonElement> videos,
        CancellationToken cancellationToken)
    {
        var pages = Math.Clamp(context.Settings.Sources.GetValueOrDefault(Kind, new()).SearchPages, 1, 3);
        var next = "";
        for (var page = 0; page < pages; page++)
        {
            var args = new List<(string, string)>
            {
                ("part", "snippet"), ("type", "video"), ("q", query), ("order", "date"), ("maxResults", "25"),
                ("fields", SearchFields),
                ("publishedAfter", context.Since.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture))
            };
            if (next.Length > 0)
            {
                args.Add(("pageToken", next));
            }

            using var response = await RequestAsync(http, "search", key, cancellationToken, args.ToArray());
            var items = response.RootElement.Field("items");
            if (items.ValueKind != JsonValueKind.Array)
            {
                throw new IntegrationException(ConnectionState.Unavailable);
            }

            videos.AddRange(items.List().Select(item => item.Clone()));
            next = response.RootElement.String("nextPageToken");
            if (next.Length == 0)
            {
                break;
            }
        }
    }

    private async Task CheckTrackedAsync(
        string key,
        SourceContext context,
        List<ContentItem> discovered,
        List<string> removed,
        CancellationToken cancellationToken)
    {
        var alreadySeen = discovered.Select(item => item.ExternalId).ToHashSet(StringComparer.Ordinal);
        var tracked = context.Tracked.Select(item => item.ExternalId).Where(id => !alreadySeen.Contains(id))
            .Distinct(StringComparer.Ordinal).Take(50).ToList();
        if (tracked.Count == 0)
        {
            return;
        }

        using var response = await RequestAsync(http, "videos", key, cancellationToken,
            ("part", "id"), ("id", string.Join(',', tracked)), ("fields", "items/id"));
        var available = response.RootElement.Field("items");
        if (available.ValueKind != JsonValueKind.Array)
        {
            throw new IntegrationException(ConnectionState.Unavailable);
        }

        var ids = available.List().Select(item => item.String("id")).ToHashSet(StringComparer.Ordinal);
        removed.AddRange(tracked.Where(id => !ids.Contains(id)).Select(id => $"{Kind}:{id}"));
    }

    private List<ContentItem> ReadItems(
        List<JsonElement> videos,
        DateTimeOffset now,
        Dictionary<string, string> handles)
    {
        var items = new List<ContentItem>();
        foreach (var video in videos)
        {
            var id = video.Field("id").String("videoId");
            if (id.Length > 0)
            {
                items.Add(CreateItem(id, video.Field("snippet"), now, handles));
            }
        }

        return items.DistinctBy(item => item.Id).ToList();
    }

    private ContentItem CreateItem(
        string id,
        JsonElement snippet,
        DateTimeOffset now,
        Dictionary<string, string> handles)
    {
        var channel = snippet.String("channelId");
        var author = handles.GetValueOrDefault(channel, WebUtility.HtmlDecode(snippet.String("channelTitle")));
        var description = ContentText.Compact(WebUtility.HtmlDecode(snippet.String("description")));
        return new(Kind, id, MaterialKind.Video, "https://www.youtube.com/watch?v=" + Uri.EscapeDataString(id),
            WebUtility.HtmlDecode(snippet.String("title")), description,
            description.Length == 0 ? ContentBasis.TitleOnly : ContentBasis.Description, author, channel,
            snippet.Timestamp("publishedAt"), now, ExpiresAt: now.AddDays(30),
            Language: ContentText.SourceTag(snippet.String("defaultLanguage")));
    }

    internal static async Task<JsonDocument> RequestAsync(
        ProviderHttp http,
        string resource,
        string key,
        CancellationToken cancellationToken,
        params (string, string)[] args)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, BaseUrl + resource + "?" + ProviderHttp.Query(args));
        request.Headers.Add("x-goog-api-key", key);
        return await http.ReadJsonAsync(request, cancellationToken);
    }
}
