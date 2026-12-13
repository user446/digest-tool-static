using System.Text.Json;
using DigestTool.Core;
using static DigestTool.Sources.Reddit.RedditPosts;
using DigestTool.Core.Networking;

namespace DigestTool.Sources.Reddit;

public sealed class RedditSource(ProviderHttp http, Func<string?> clientId, Func<string?> refreshToken)
    : IContentSource
{
    public SourceKind Kind => SourceKind.Reddit;

    public async Task<SourceResult> CollectAsync(
        SourceContext context,
        CancellationToken cancellationToken)
    {
        var query = SourceSupport.QuotedOrQuery(context.Settings, 500);
        var token = await RedditAccess.GetAsync(http, clientId, refreshToken, cancellationToken);
        var result = new List<ContentItem>();
        var removed = new List<string>();
        var searched = false;
        try
        {
            if (query.Length > 0)
            {
                await CollectSearchAsync(context, token, query, result, cancellationToken);
            }

            searched = true;
            await CollectCommunitiesAsync(context, token, result, cancellationToken);
            await CheckTrackedAsync(context, token, result, removed, cancellationToken);
            if (SelectThread(context, result, removed) is { } thread)
            {
                await CollectThreadAsync(context, token, thread, result, cancellationToken);
            }
        }
        catch (IntegrationException exception) when (searched || result.Count > 0)
        {
            var state = result.Count == 0 && exception.State == ConnectionState.RateLimited
                ? SourceState.RateLimited
                : SourceState.Partial;
            return new(state, RecentItems(result, context.Since), removed, exception.RetryAt, exception.Message);
        }

        return new(SourceState.Checked, RecentItems(result, context.Since), removed);
    }

    private static List<ContentItem> RecentItems(List<ContentItem> items, DateTimeOffset since)
    {
        return items.Where(item => item.PublishedAt == null || item.PublishedAt >= since)
            .DistinctBy(item => item.Id)
            .ToList();
    }

    private static ContentItem? SelectThread(
        SourceContext context,
        List<ContentItem> discovered,
        List<string> removed)
    {
        var filter = new Core.Filtering.ContentFilter(context.Settings);
        var roots = context.Tracked.Concat(discovered)
            .Where(item => item.Material == MaterialKind.Discussion && !removed.Contains(item.Id))
            .Where(item => filter.IsRelevant(item) && filter.IsAllowed(item))
            .DistinctBy(item => item.ExternalId)
            .OrderBy(item => item.ExternalId, StringComparer.Ordinal)
            .ToList();
        return roots.Count == 0 ? null : roots[SourceSupport.DailySelection(context.Now, roots.Count)];
    }

    private async Task CollectCommunitiesAsync(
        SourceContext context,
        string token,
        List<ContentItem> result,
        CancellationToken cancellationToken)
    {
        var communities = context.Settings.Sources.GetValueOrDefault(Kind, new()).Communities
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(name => name.Length <= 24 && name.All(character => char.IsAsciiLetterOrDigit(character) || character == '_'))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(4);
        var names = string.Join('+', communities);
        if (names.Length == 0)
        {
            return;
        }

        using var request = MakeRequest($"https://oauth.reddit.com/r/{names}/new?limit=20&raw_json=1", token);
        using var response = await http.ReadJsonAsync(request, cancellationToken);
        result.AddRange(ReadListing(response.RootElement, context).Items);
    }

    private async Task CollectSearchAsync(
        SourceContext context,
        string token,
        string query,
        List<ContentItem> result,
        CancellationToken cancellationToken)
    {
        string? after = null;
        var pages = Math.Clamp(context.Settings.Sources.GetValueOrDefault(Kind, new()).SearchPages, 1, 3);
        for (var page = 0; page < pages; page++)
        {
            using var response = await SearchAsync(token, query, after, cancellationToken);
            var listing = ReadListing(response.RootElement, context);
            result.AddRange(listing.Items);
            after = listing.After;
            if (after.Length == 0 || listing.PastCutoff)
            {
                break;
            }
        }
    }

    private async Task CheckTrackedAsync(
        SourceContext context,
        string token,
        List<ContentItem> discovered,
        List<string> removed,
        CancellationToken cancellationToken)
    {
        var alreadySeen = discovered.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var tracked = context.Tracked.Where(item => !alreadySeen.Contains(item.Id)).Take(100).ToList();
        if (tracked.Count == 0)
        {
            return;
        }

        var ids = string.Join(',', tracked.Select(item => item.ExternalId));
        var url = "https://oauth.reddit.com/api/info?" + ProviderHttp.Query(("id", ids), ("raw_json", "1"));
        using var request = MakeRequest(url, token);
        using var response = await http.ReadJsonAsync(request, cancellationToken);
        var rows = response.RootElement.Field("data").Field("children");
        if (rows.ValueKind != JsonValueKind.Array)
        {
            throw new IntegrationException(ConnectionState.Unavailable);
        }

        var retained = rows.List().Select(item => item.Field("data"))
            .Where(item => !Deleted(item)).Select(item => item.String("name")).ToHashSet(StringComparer.Ordinal);
        removed.AddRange(tracked.Where(item => !retained.Contains(item.ExternalId)).Select(item => item.Id));
    }

    private async Task CollectThreadAsync(
        SourceContext context,
        string token,
        ContentItem root,
        List<ContentItem> result,
        CancellationToken cancellationToken)
    {
        var linkId = root.ExternalId.Replace("t3_", "", StringComparison.Ordinal);
        var url = $"https://oauth.reddit.com/comments/{Uri.EscapeDataString(linkId)}?sort=new&limit=20&depth=3&raw_json=1";
        using var request = MakeRequest(url, token);
        using var response = await http.ReadJsonAsync(request, cancellationToken);
        if (response.RootElement.ValueKind != JsonValueKind.Array || response.RootElement.GetArrayLength() < 2)
        {
            throw IntegrationException.Invalid("Missing Reddit comment listing");
        }

        foreach (var listing in response.RootElement.List().Skip(1))
        {
            foreach (var comment in Comments(listing))
            {
                if (comment.UnixTime("created_utc") < context.Since ||
                    Deleted(comment) || comment.String("body").Length == 0)
                {
                    continue;
                }

                var id = comment.String("name");
                if (id.Length == 0)
                {
                    continue;
                }
                result.Add(new(Kind, id, MaterialKind.Reply, RedditUrl(comment.String("permalink")),
                    root.Title, ContentText.Compact(comment.String("body")),
                    ContentBasis.FullText, comment.String("author"), comment.String("author_fullname"),
                    comment.UnixTime("created_utc"), context.Now, root.ExternalId, root.Url,
                    ExpiresAt: context.Now.AddDays(2)));
            }
        }
    }

    private async Task<JsonDocument> SearchAsync(
        string token,
        string query,
        string? after,
        CancellationToken cancellationToken)
    {
        var arguments = new List<(string, string)>
        {
            ("q", query),
            ("sort", "new"),
            ("t", "week"),
            ("limit", "50"),
            ("raw_json", "1")
        };
        if (!string.IsNullOrEmpty(after))
        {
            arguments.Add(("after", after));
        }
        using var request = MakeRequest("https://oauth.reddit.com/search?" + ProviderHttp.Query(arguments.ToArray()), token);
        return await http.ReadJsonAsync(request, cancellationToken);
    }

    private static HttpRequestMessage MakeRequest(string url, string token)
    {
        var request = SourceSupport.Bearer(url, token);
        request.Headers.UserAgent.ParseAdd(SourceSupport.UserAgent);
        return request;
    }
}
