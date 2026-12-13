using System.Text.Json;
using DigestTool.Core.Networking;
using HtmlAgilityPack;
using static DigestTool.Sources.Web.PublicationParser;

namespace DigestTool.Sources.Web;

internal sealed record ArticleDates(DateTimeOffset? Published, DateTimeOffset? Updated)
{
    public static ArticleDates Read(HtmlNode document, HtmlNode? article)
    {
        var published = Metadata(document, "article:published_time", "datePublished");
        var updated = Metadata(document, "article:modified_time", "dateModified");
        foreach (var script in document.Descendants("script"))
        {
            if (script.GetAttributeValue("type", "") != "application/ld+json")
            {
                continue;
            }

            try
            {
                var data = JsonElement.Parse(script.InnerText);
                foreach (var item in Entries(data))
                {
                    published ??= ParseDate(item.String("datePublished"));
                    updated ??= ParseDate(item.String("dateModified"));
                }
            }
            catch (JsonException)
            {
                continue;
            }
        }

        if (published == null && updated == null)
        {
            var time = article?.SelectSingleNode(".//time[@datetime]");
            published = ParseDate(time?.GetAttributeValue("datetime", ""));
        }

        return new(published, updated);
    }

    private static DateTimeOffset? Metadata(HtmlNode document, string property, string item)
    {
        var node = document.SelectSingleNode($"//meta[@property='{property}' or @name='{property}' or @itemprop='{item}']");
        var time = document.SelectSingleNode($"//time[@itemprop='{item}']");
        return ParseDate(node?.GetAttributeValue("content", "")) ?? ParseDate(time?.GetAttributeValue("datetime", ""));
    }

    private static IEnumerable<JsonElement> Entries(JsonElement data)
    {
        if (data.ValueKind == JsonValueKind.Array)
        {
            return data.EnumerateArray();
        }

        return data.Field("@graph").List().Prepend(data);
    }
}
