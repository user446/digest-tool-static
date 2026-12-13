using System.Text.Json;
using DigestTool.Core;
using DigestTool.Core.Networking;

namespace DigestTool.Sources.Reddit;

internal static class RedditPosts
{
    public static (List<ContentItem> Items, string After, bool PastCutoff) ReadListing(
        JsonElement response,
        SourceContext context)
    {
        var listing = response.Field("data");
        var children = listing.Field("children");
        if (children.ValueKind != JsonValueKind.Array)
        {
            throw new IntegrationException(ConnectionState.Unavailable);
        }

        var result = new List<ContentItem>();
        var pastCutoff = false;
        foreach (var entry in children.List())
        {
            var post = entry.Field("data");
            if (post.UnixTime("created_utc") < context.Since)
            {
                pastCutoff = true;
            }

            if (CreatePost(post, context.Now) is { } item)
            {
                result.Add(item);
            }
        }

        return (result, listing.String("after"), pastCutoff);
    }

    public static IEnumerable<JsonElement> Comments(JsonElement listing)
    {
        foreach (var child in listing.Field("data").Field("children").List())
        {
            if (child.String("kind") != "t1")
            {
                continue;
            }

            var comment = child.Field("data");
            yield return comment;
            foreach (var reply in Comments(comment.Field("replies")))
            {
                yield return reply;
            }
        }
    }

    private static ContentItem? CreatePost(JsonElement post, DateTimeOffset now)
    {
        var id = post.String("name");
        if (id.Length == 0 || Deleted(post) || post.String("subreddit_type") is "private" or "employees_only")
        {
            return null;
        }

        var text = ContentText.Compact(post.String("selftext"));
        var target = post.String("url_overridden_by_dest");
        var repost = post.String("crosspost_parent").Length > 0 && text.Length == 0;
        return new(SourceKind.Reddit, id, MaterialKind.Discussion, RedditUrl(post.String("permalink")),
            ContentText.Compact(post.String("title"), 400), text,
            text.Length > 0 ? ContentBasis.FullText : ContentBasis.TitleOnly,
            post.String("author"), post.String("author_fullname"), post.UnixTime("created_utc"), now,
            id, OriginalUrl: target, IsRepost: repost, ExpiresAt: now.AddDays(2));
    }

    public static bool Deleted(JsonElement item)
    {
        return item.String("author") is "" or "[deleted]" ||
            item.String("body") is "[removed]" or "[deleted]" || item.String("selftext") is "[removed]" or "[deleted]";
    }

    public static string RedditUrl(string path)
    {
        return path.StartsWith('/') ? "https://www.reddit.com" + path : "";
    }
}
