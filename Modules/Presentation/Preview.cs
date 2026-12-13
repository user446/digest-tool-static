using System.Text;
using DigestTool.Core;

namespace DigestTool.Presentation;

public static class Preview
{
    public static string Demo(IReadOnlyList<DigestIssue> issues)
    {
        return Document("Демо", issues, "<p>Пример выпуска. Сбор и обработка материалов отключены.</p>");
    }

    public static string Live(Archive archive)
    {
        return Document("Live", archive.Issues, Coverage.Render(archive.Report, archive.Pending.Count));
    }

    private static string Document(string mode, IReadOnlyList<DigestIssue> issues, string coverage)
    {
        var feed = new PublicationFeed(issues);
        var html = new StringBuilder();
        html.AppendLine($"""
            <!doctype html>
            <html lang="ru">
            <head>
              <meta charset="utf-8">
              <meta name="viewport" content="width=device-width, initial-scale=1">
              <meta name="theme-color" content="#16101a">
              <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; font-src data:; base-uri 'none'; form-action 'none'">
              <meta name="referrer" content="no-referrer">
              <title>Butcher Hero · Дайджест · {mode}</title>
              <style>
            {PreviewAssets.Styles.Value}
              </style>
            </head>
            <body id="top">
              <header class="masthead">
                <div class="wrap banner">
                  <p class="label">Обзор сообщества <span>◆</span> {mode}</p>
                  <h1>Дайджест <em>Butcher Hero</em></h1>
                </div>
              </header>
              <main class="wrap layout">
                <aside>
                  <details class="status" open>
                    <summary>Статус</summary>
                    <div class="report">{coverage}</div>
                  </details>
                </aside>
                <div class="feed">
            """);
        feed.Append(html);
        html.AppendLine("""
                </div>
              </main>
              <footer class="wrap"><span>Время московское · UTC+3</span><a href="#top">Наверх ↑</a></footer>
            </body>
            </html>
            """);
        return html.ToString();
    }
}
