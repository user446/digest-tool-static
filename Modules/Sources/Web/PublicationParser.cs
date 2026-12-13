using System.Globalization;
using System.Net;
using System.Xml;
using System.Xml.Linq;
using DigestTool.Core;
using DigestTool.Core.Networking;
using HtmlAgilityPack;

namespace DigestTool.Sources.Web;

public sealed class PublicationParser
{
    public IReadOnlyList<ContentItem> ReadFeed(WebDocument document, DateTimeOffset capturedAt)
    {
        try
        {
            using var input = new StringReader(document.Text);
            using var xml = XmlReader.Create(input, new()
            {
                XmlResolver = null, DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 1_500_000
            });
            var feed = XDocument.Load(xml);
            if (feed.Root?.Name.LocalName is not ("rss" or "feed" or "RDF"))
            {
                throw new IntegrationException(ConnectionState.Unavailable);
            }

            return feed.Descendants().Where(element => element.Name.LocalName is "item" or "entry")
                .Take(100).Select(element => ReadEntry(element, document.Address, capturedAt))
                .OfType<ContentItem>().ToList();
        }
        catch (XmlException)
        {
            throw new IntegrationException(ConnectionState.Unavailable);
        }
    }

    public IReadOnlyList<Uri> ReadIndex(WebDocument document)
    {
        var html = Parse(document.Text);
        var root = html.DocumentNode.SelectSingleNode("//main|//article") ?? html.DocumentNode;
        var indexPath = document.Address.AbsolutePath.TrimEnd('/');
        return root.Descendants("a")
            .Select(node => node.GetAttributeValue("href", ""))
            .Select(link => RelativeLink(document.Address, link))
            .OfType<Uri>()
            .Where(link => link.IdnHost == document.Address.IdnHost)
            .Where(link => link.AbsolutePath.TrimEnd('/') != indexPath)
            .Where(link => link.AbsolutePath.Trim('/').Length > 0)
            .DistinctBy(link => ContentText.UrlKey(link.AbsoluteUri))
            .Take(80)
            .ToList();
    }

    public ContentItem? ReadArticle(
        WebDocument document,
        DateTimeOffset capturedAt,
        SourceKind source = SourceKind.Web)
    {
        var html = Parse(document.Text);
        var head = html.DocumentNode;
        var title = Metadata(head, "og:title") ?? head.SelectSingleNode("//h1")?.InnerText
            ?? head.SelectSingleNode("//title")?.InnerText;
        var area = head.SelectSingleNode("//article") ?? head.SelectSingleNode("//main");
        var body = area is null ? "" : ContentText.Compact(string.Join(" ", area.Descendants("p").Select(node => Plain(node.InnerText))));
        var description = Plain(Metadata(head, "description") ?? Metadata(head, "og:description"));
        var dates = ArticleDates.Read(head, area);
        var canonical = head.SelectSingleNode("//link[@rel='canonical']")?.Attributes["href"]?.Value;
        var language = area?.GetAttributeValue("lang", "") ?? "";
        if (language.Length == 0)
        {
            language = head.SelectSingleNode("//html")?.GetAttributeValue("lang", "") ?? "";
        }

        var parsed = RelativeLink(document.Address, canonical);
        var target = parsed?.IdnHost == document.Address.IdnHost ? parsed : document.Address;
        return Create(source, target, Plain(title), body.Length >= 100 ? body : description,
            body.Length >= 100 ? ContentBasis.Excerpt : ContentBasis.Description,
            Plain(Metadata(head, "author") ?? document.Address.IdnHost), dates.Published, capturedAt, language, dates.Updated);
    }

    private static ContentItem? ReadEntry(XElement item, Uri origin, DateTimeOffset capturedAt)
    {
        var elements = item.Elements().ToList();
        var link = elements.FirstOrDefault(element => element.Name.LocalName == "link" &&
            (string?)element.Attribute("rel") is null or "alternate");
        var url = RelativeLink(origin, (string?)link?.Attribute("href") ?? link?.Value);
        if (url is null)
        {
            return null;
        }

        var author = Value(elements, "creator", "author");
        var language = item.AncestorsAndSelf().Select(entry => (string?)entry.Attribute(XNamespace.Xml + "lang"))
            .FirstOrDefault(tag => !string.IsNullOrWhiteSpace(tag));
        return Create(SourceKind.Web, url, Plain(Value(elements, "title")),
            StripHtml(Value(elements, "description", "summary", "content")), ContentBasis.Excerpt,
            author.Length > 0 ? author : url.IdnHost,
            ParseDate(Value(elements, "pubDate", "published", "date")), capturedAt, language,
            ParseDate(Value(elements, "updated")));
    }

    private static ContentItem? Create(
        SourceKind source,
        Uri address,
        string title,
        string text,
        ContentBasis basis,
        string author,
        DateTimeOffset? published,
        DateTimeOffset captured,
        string? language,
        DateTimeOffset? updated)
    {
        if (title.Length == 0)
        {
            return null;
        }

        var material = Classify(title, address.AbsolutePath);
        var url = address.GetLeftPart(UriPartial.Query);
        return new(source, ContentText.Hash(ContentText.UrlKey(url)), material, url, ContentText.Compact(title, 400),
            text, text.Length == 0 ? ContentBasis.TitleOnly : basis, author, null, published, captured,
            Language: ContentText.SourceTag(language), UpdatedAt: updated);
    }

    private static MaterialKind Classify(string title, string path)
    {
        var words = ContentText.Normalize($"{title} {path}");
        if (words.Contains("guide") || words.Contains("гайд"))
        {
            return MaterialKind.Guide;
        }

        if (words.Contains("review") || words.Contains("обзор"))
        {
            return MaterialKind.Review;
        }

        if (words.Split(' ').Contains("news") || words.Contains("новост"))
        {
            return MaterialKind.News;
        }

        return MaterialKind.Article;
    }

    private static HtmlDocument Parse(string text)
    {
        var html = new HtmlDocument();
        html.LoadHtml(text);
        return html;
    }

    private static Uri? RelativeLink(Uri origin, string? reference)
    {
        if (!string.IsNullOrWhiteSpace(reference) && Uri.TryCreate(origin, WebUtility.HtmlDecode(reference), out var href) &&
            PublicWebAddress.TryParse(href.AbsoluteUri, out var publicUrl))
        {
            return publicUrl;
        }

        return null;
    }

    private static string Value(List<XElement> elements, params string[] fields)
    {
        return elements.FirstOrDefault(element => fields.Contains(element.Name.LocalName))?.Value.Trim() ?? "";
    }

    private static string? Metadata(HtmlNode head, string field)
    {
        return head.SelectSingleNode(
            $"//meta[@property='{field}' or @name='{field}']")?.Attributes["content"]?.Value;
    }

    private static string Plain(string? text)
    {
        return ContentText.Compact(WebUtility.HtmlDecode(text));
    }

    private static string StripHtml(string html)
    {
        return Plain(Parse(html).DocumentNode.InnerText);
    }

    internal static DateTimeOffset? ParseDate(string? value)
    {
        return DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date) ? date : null;
    }
}
