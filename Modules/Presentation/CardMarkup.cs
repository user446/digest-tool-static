using System.Text;
using DigestTool.Core;
using DigestTool.Core.Networking;
using static System.Net.WebUtility;

namespace DigestTool.Presentation;

internal static class CardMarkup
{
    public static void Append(StringBuilder html, DigestCard card, int issue, int position)
    {
        var types = string.Join(" · ", card.Evidence.Select(item => TypeLabel(item.Material)).Distinct());
        var platforms = string.Join(" · ", card.Evidence.Select(item => item.Source).Distinct());
        html.AppendLine($"""
            <article class="card tone-{position % 4}">
              <div class="card-bar">
                <span>{types} · {platforms}</span>
                <span class="issue">Выпуск №{issue}</span>
              </div>
              <h4>{HtmlEncode(card.Title)}</h4>
              <p class="summary">{HtmlEncode(card.Summary)}</p>
            """);
        if (card.Claims.Count > 0)
        {
            AppendClaims(html, card);
        }

        html.AppendLine("  <ol>");
        foreach (var link in card.Evidence)
        {
            AppendLink(html, link);
        }

        html.AppendLine("  </ol>");
        html.AppendLine("</article>");
    }

    private static void AppendClaims(StringBuilder html, DigestCard card)
    {
        html.AppendLine($"<details class=\"claims\"><summary>Тезисы · {card.Claims.Count}</summary>");
        foreach (var claim in card.Claims)
        {
            var links = card.Evidence.Where(link => claim.EvidenceIds.Contains(link.Id));
            var citations = string.Join(" ", links.Select(link => Anchor(link.Url, $"[{Position(card, link)}]")));
            html.AppendLine($"  <p class=\"claim\"><b>{ClaimLabel(claim.Kind)}</b> {HtmlEncode(claim.Text)} {citations}</p>");
        }

        html.AppendLine("</details>");
    }

    private static int Position(DigestCard card, Evidence link)
    {
        return card.Evidence.TakeWhile(item => item.Id != link.Id).Count() + 1;
    }

    private static void AppendLink(StringBuilder html, Evidence link)
    {
        var author = string.IsNullOrWhiteSpace(link.Author) ? link.Source.ToString() : link.Author;
        var label = author + " ↗";
        var date = SourceDate(link);
        var thread = link.ThreadUrl != null && link.ThreadUrl != link.Url
            ? " · " + Anchor(link.ThreadUrl, "Вся ветка")
            : "";
        var basis = link.Basis switch
        {
            ContentBasis.TitleOnly => " · Только заголовок",
            ContentBasis.Description => " · По описанию",
            ContentBasis.Excerpt => " · По фрагменту",
            _ => ""
        };
        html.AppendLine($"    <li>{Anchor(link.Url, label)}{thread}<span>{date}{basis}</span></li>");
    }

    private static string SourceDate(Evidence link)
    {
        var label = link.PublishedAt != null ? "Опубликовано" : link.UpdatedAt != null ? "Обновлено" : "Найдено";
        var timestamp = link.PublishedAt ?? link.UpdatedAt ?? link.CollectedAt;
        return FormattableString.Invariant($"{label} {DigestTime.Day(timestamp):dd.MM.yyyy}");
    }

    private static string Anchor(string url, string text)
    {
        return PublicWebAddress.TrySourceLink(url, out var uri)
            ? $"<a href=\"{HtmlEncode(uri.AbsoluteUri)}\" rel=\"noreferrer\">{HtmlEncode(text)}</a>"
            : HtmlEncode(text);
    }

    private static string ClaimLabel(ClaimKind kind) => kind switch
    {
        ClaimKind.Opinion => "Мнение",
        ClaimKind.BugReport => "Сообщение об ошибке",
        ClaimKind.Disputed => "Спорный вопрос",
        _ => "По данным источника"
    };

    private static string TypeLabel(MaterialKind kind) => kind switch
    {
        MaterialKind.News => "Новость",
        MaterialKind.Article => "Статья",
        MaterialKind.Review => "Обзор",
        MaterialKind.Guide => "Гайд",
        MaterialKind.Video => "Видео",
        MaterialKind.Reply => "Ответ",
        _ => "Обсуждение"
    };
}
