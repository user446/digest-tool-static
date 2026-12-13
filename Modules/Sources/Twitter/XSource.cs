using System.Globalization;
using System.Text.Json;
using DigestTool.Core;
using DigestTool.Core.Networking;

namespace DigestTool.Sources.Twitter;

public sealed class XSource(ProviderHttp http, Func<string?> accessKey) : IContentSource
{
    public SourceKind Kind => SourceKind.X;
    private const string BaseUrl = "https://api.x.com/2/tweets";
    private const string Fields = "created_at,author_id,conversation_id,referenced_tweets,lang";

    public async Task<SourceResult> CollectAsync(
        SourceContext context,
        CancellationToken cancellationToken)
    {
        var query = BuildQuery(context);
        var token = SourceSupport.Required(accessKey());
        var items = new List<ContentItem>();
        var removed = new List<string>();
        var incomplete = false;
        try
        {
            incomplete = await CollectSearchAsync(context, token, query, items, cancellationToken);
            await CheckTrackedAsync(context, token, items, removed, cancellationToken);
        }
        catch (IntegrationException exception) when (items.Count > 0 || incomplete)
        {
            return new(SourceState.Partial, items.DistinctBy(item => item.Id).ToList(), removed, exception.RetryAt, exception.Message);
        }

        return new(incomplete ? SourceState.Partial : SourceState.Checked,
            items.DistinctBy(item => item.Id).ToList(), removed);
    }

    private static string BuildQuery(SourceContext context)
    {
        var query = SourceSupport.QuotedOrQuery(context.Settings, 425);
        if (query.Length == 0)
        {
            throw new IntegrationException(ConnectionState.SetupRequired);
        }

        var threads = context.Tracked.Where(item => !item.IsRepost)
            .Select(item => item.ThreadId ?? item.ExternalId).Where(IsId)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        if (threads.Count == 0)
        {
            return query;
        }

        var thread = threads[SourceSupport.DailySelection(context.Now, threads.Count)];
        return $"({query}) OR (conversation_id:{thread} is:reply)";
    }

    private async Task<bool> CollectSearchAsync(
        SourceContext context,
        string token,
        string query,
        List<ContentItem> items,
        CancellationToken cancellationToken)
    {
        string? next = null;
        var pages = Math.Clamp(context.Settings.Sources.GetValueOrDefault(Kind, new()).SearchPages, 1, 3);
        var oldest = context.Now.AddDays(-7).AddMinutes(2);
        var since = context.Since > oldest ? context.Since : oldest;
        var incomplete = false;
        for (var page = 0; page < pages; page++)
        {
            using var response = await SearchAsync(token, query, since, next, cancellationToken);
            var body = response.RootElement;
            if (body.Field("meta").Field("result_count").ValueKind != JsonValueKind.Number)
            {
                throw new IntegrationException(ConnectionState.Unavailable);
            }

            var authors = Authors(body);
            foreach (var post in body.Field("data").List())
            {
                if (CreateItem(post, authors, context.Now) is { } item)
                {
                    items.Add(item);
                }
            }

            incomplete |= body.Field("errors").List().Any();
            next = body.Field("meta").String("next_token");
            if (next.Length == 0)
            {
                break;
            }
        }

        return incomplete;
    }

    private async Task CheckTrackedAsync(
        SourceContext context,
        string token,
        List<ContentItem> discovered,
        List<string> removed,
        CancellationToken cancellationToken)
    {
        var alreadySeen = discovered.Select(item => item.ExternalId).ToHashSet(StringComparer.Ordinal);
        var tracked = context.Tracked.Select(item => item.ExternalId)
            .Where(id => IsId(id) && !alreadySeen.Contains(id)).Take(100).ToList();
        if (tracked.Count == 0)
        {
            return;
        }

        var url = BaseUrl + "?" + ProviderHttp.Query(("ids", string.Join(',', tracked)));
        using var request = SourceSupport.Bearer(url, token);
        using var response = await http.ReadJsonAsync(request, cancellationToken);
        foreach (var error in response.RootElement.Field("errors").List())
        {
            var id = error.String("resource_id");
            if (tracked.Contains(id) &&
                (error.String("type").EndsWith("/resource-not-found", StringComparison.Ordinal) ||
                 error.String("type").EndsWith("/not-authorized-for-resource", StringComparison.Ordinal)))
            {
                removed.Add($"{Kind}:{id}");
            }
        }
    }

    private async Task<JsonDocument> SearchAsync(
        string token,
        string query,
        DateTimeOffset? since,
        string? next,
        CancellationToken cancellationToken)
    {
        var args = new List<(string, string)>
        {
            ("query", query), ("max_results", "10"), ("tweet.fields", Fields),
            ("expansions", "author_id"), ("user.fields", "username")
        };
        if (since is { } date)
        {
            args.Add(("start_time", date.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)));
        }

        if (!string.IsNullOrEmpty(next))
        {
            args.Add(("next_token", next));
        }

        using var request = SourceSupport.Bearer(BaseUrl + "/search/recent?" + ProviderHttp.Query(args.ToArray()), token);
        return await http.ReadJsonAsync(request, cancellationToken);
    }

    private ContentItem? CreateItem(
        JsonElement post,
        Dictionary<string, string> authors,
        DateTimeOffset now)
    {
        var id = post.String("id");
        if (!IsId(id))
        {
            return null;
        }

        var text = ContentText.Compact(post.String("text"));
        var authorId = post.String("author_id");
        var author = authors.GetValueOrDefault(authorId, "");
        var thread = post.String("conversation_id");
        var references = post.Field("referenced_tweets").List().ToList();
        var reply = references.Any(reference => reference.String("type") == "replied_to");
        var repost = references.Any(reference => reference.String("type") == "retweeted");
        return new(Kind, id, reply ? MaterialKind.Reply : MaterialKind.Discussion, $"https://x.com/i/web/status/{id}",
            ContentText.Compact(text, 130), text, ContentBasis.FullText, author, authorId,
            post.Timestamp("created_at"), now, thread,
            IsId(thread) ? $"https://x.com/i/web/status/{thread}" : null,
            IsRepost: repost, ExpiresAt: now.AddDays(7), Language: ContentText.SourceTag(post.String("lang")));
    }

    private static bool IsId(string value)
    {
        return value.Length is > 0 and <= 20 && value.All(char.IsAsciiDigit);
    }

    private static Dictionary<string, string> Authors(JsonElement response)
    {
        return response.Field("includes").Field("users").List().GroupBy(author => author.String("id"))
            .ToDictionary(group => group.Key, group => group.First().String("username"), StringComparer.Ordinal);
    }
}
