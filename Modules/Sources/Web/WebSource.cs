using DigestTool.Core;

namespace DigestTool.Sources.Web;

public sealed class WebSource(WebInput input, PublicWebClient client, PublicationParser parser) : IContentSource
{
    public SourceKind Kind => SourceKind.Web;
    public string Name => $"Web {new Uri(input.Url).IdnHost} {input.Kind} {ContentText.Hash(input.Url)[..6]}";

    public async Task<SourceResult> CollectAsync(SourceContext context, CancellationToken cancellationToken)
    {
        var document = await client.ReadAsync(input.Url, cancellationToken, restrictToHost: true);
        return input.Kind switch
        {
            WebInputKind.Feed => new(SourceState.Checked, parser.ReadFeed(document, context.Now)),
            WebInputKind.Article => new(SourceState.Checked, [Article(document, context.Now)]),
            WebInputKind.Index => await ReadIndexAsync(document, context, cancellationToken),
            _ => throw new IntegrationException(ConnectionState.SetupRequired)
        };
    }

    private async Task<SourceResult> ReadIndexAsync(
        WebDocument document,
        SourceContext context,
        CancellationToken cancellationToken)
    {
        var urls = parser.ReadIndex(document);
        if (urls.Count == 0)
        {
            throw IntegrationException.Invalid("No article links found");
        }

        var known = context.Tracked.Select(item => ContentText.UrlKey(item.Url)).ToHashSet();
        var items = new List<ContentItem>();
        IntegrationException? failure = null;
        foreach (var url in urls.Where(url => !known.Contains(ContentText.UrlKey(url.AbsoluteUri))).Take(2))
        {
            try
            {
                var article = await client.ReadAsync(url.AbsoluteUri, cancellationToken, restrictToHost: true);
                items.Add(Article(article, context.Now));
            }
            catch (IntegrationException exception)
            {
                failure = exception;
                if (exception.RetryAt.HasValue)
                {
                    break;
                }
            }
        }

        if (failure != null && items.Count == 0)
        {
            throw failure;
        }

        return new(failure == null ? SourceState.Checked : SourceState.Partial, items,
            RetryAt: failure?.RetryAt, Reason: failure?.Message);
    }

    private ContentItem Article(WebDocument document, DateTimeOffset now)
    {
        return parser.ReadArticle(document, now) ?? throw IntegrationException.Invalid("Missing article title");
    }
}
