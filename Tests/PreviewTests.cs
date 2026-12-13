using DigestTool.Core;
using DigestTool.Demo;
using DigestTool.Presentation;
using DigestTool.Sources.Web;

namespace DigestTool.Tests;

public sealed class PreviewTests
{
    [Fact]
    public void DemoCombinesTwoIssuesBySourceDateAndKeepsTheIssueNumbers()
    {
        var demo = SavedIssues.Read();
        var html = Preview.Demo(demo);
        Assert.Equal(2, demo.Count);
        Assert.Equal(4, demo.Sum(issue => issue.Cards.Count));
        Assert.Contains("Демо", html);
        Assert.DoesNotContain("id=\"day-2026-12-07\"", html);
        Assert.Contains("Обновлено 05.12.2026", html);
        var firstDay = html[html.IndexOf("<section", StringComparison.Ordinal)..html.IndexOf("</section>", StringComparison.Ordinal)];
        Assert.Contains("5 декабря 2026", firstDay);
        var groups = firstDay.Split("<h3 class=\"issue-line\">");
        Assert.Equal(3, groups.Length);
        Assert.Contains("Выпуск №2 · <time datetime=\"2026-12-07\">7 декабря 2026</time>", groups[1]);
        Assert.Contains("Выпуск №1 · <time datetime=\"2026-12-06\">6 декабря 2026</time>", groups[2]);
        Assert.Contains("Как выбрать предметы для сборки", groups[1]);
        Assert.DoesNotContain("Как сравнивать снаряжение", groups[1]);
        Assert.Contains("Как сравнивать снаряжение", groups[2]);
        Assert.DoesNotContain("Обновлено 04.12.2026", firstDay);
        Assert.DoesNotContain("<img", html);
        Assert.DoesNotContain("<script", html);
        Assert.DoesNotContain("Live", html);
    }

    [Fact]
    public void PublicationDateTakesPriorityOverUpdatesAndDigestDate()
    {
        var page = new WebDocument(new Uri("https://example.org/guide"), """
            <script type="application/ld+json">
              {"@graph":[{"datePublished":"2026-12-02T23:00:00Z","dateModified":"2026-12-09"}]}
            </script>
            <article><h1>Independent guide</h1><p>New information</p></article>
            """);
        var item = new PublicationParser().ReadArticle(page, DateTimeOffset.UtcNow)!;
        var card = new DigestCard("guide", item.Title, "Текст", [item.ToEvidence()], [], null);
        var html = Preview.Live(new Archive { Issues = [new(new(2026, 12, 13), RunMode.Live, [card], 9)] });
        Assert.Contains("3 декабря 2026", html);
        Assert.Contains("Опубликовано 03.12.2026", html);
        Assert.Contains("Выпуск №9 · <time datetime=\"2026-12-13\">13 декабря 2026</time>", html);
        Assert.Contains("<span class=\"issue\">Выпуск №9</span>", html);
    }

    [Fact]
    public void TitleOnlyFeedCannotSupportClaimsOrExecutableMarkup()
    {
        var feed = new WebDocument(new Uri("https://example.org/rss"), """
            <rss version="2.0">
              <channel>
                <item>
                  <title>Butcher Hero &lt;script&gt;alert()&lt;/script&gt;</title>
                  <link>https://example.org/guide</link>
                </item>
              </channel>
            </rss>
            """);
        var item = Assert.Single(new PublicationParser().ReadFeed(feed, DateTimeOffset.UtcNow));
        var draft = new CardDraft("topic", "Untrusted", "Unfounded", [item.Id], []);
        var cards = CardValidation.Validate(new([item], []), new([draft], []), "test:free");
        var html = Preview.Live(new Archive { Issues = [new(new(2026, 12, 13), RunMode.Live, cards)] });
        Assert.Contains("только заголовок", html);
        Assert.Contains("&lt;script&gt;", html);
        Assert.DoesNotContain("<script>", html);
        Assert.DoesNotContain("Unfounded", html);
    }
}
