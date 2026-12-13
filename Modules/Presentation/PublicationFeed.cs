using System.Globalization;
using System.Text;
using DigestTool.Core;

namespace DigestTool.Presentation;

internal sealed class PublicationFeed
{
    private static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");
    private sealed record Entry(DigestCard Card, int Number, DateOnly IssueDate);
    private readonly List<IGrouping<DateOnly, Entry>> _days;

    public PublicationFeed(IReadOnlyList<DigestIssue> issues)
    {
        _days = DigestIssue.WithNumbers(issues)
            .OrderByDescending(issue => issue.Number)
            .SelectMany(issue => issue.Cards.Select(card => new Entry(card, issue.Number, issue.Date)))
            .GroupBy(entry => CardDate(entry.Card))
            .OrderByDescending(day => day.Key)
            .ToList();
    }

    private static DateOnly CardDate(DigestCard card)
    {
        var timestamp = card.Evidence.Max(item => item.PublishedAt)
            ?? card.Evidence.Max(item => item.UpdatedAt)
            ?? card.Evidence.Max(item => item.CollectedAt);
        return DigestTime.Day(timestamp);
    }

    public void Append(StringBuilder html)
    {
        if (_days.Count == 0)
        {
            html.AppendLine("<p class=\"empty\">Пока нет опубликованных выпусков.</p>");
            return;
        }

        if (_days.Count > 1)
        {
            AppendArchive(html);
        }

        foreach (var day in _days)
        {
            AppendDay(html, day);
        }
    }

    private static void AppendDay(StringBuilder html, IGrouping<DateOnly, Entry> day)
    {
        html.AppendLine($"<section id=\"day-{day.Key:O}\">");
        html.AppendLine($"<h2>{DateLabel(day.Key)}</h2>");
        var position = 0;
        foreach (var issue in day.GroupBy(entry => (entry.Number, entry.IssueDate)))
        {
            var (number, date) = issue.Key;
            html.AppendLine($"<h3 class=\"issue-line\">Выпуск №{number} · {DateLabel(date)}</h3>");
            html.AppendLine("<div class=\"cards\">");
            foreach (var entry in issue)
            {
                CardMarkup.Append(html, entry.Card, number, position++);
            }

            html.AppendLine("</div>");
        }

        html.AppendLine("</section>");
    }

    private static string DateLabel(DateOnly date)
    {
        return $"<time datetime=\"{date:O}\">{date.ToString("d MMMM yyyy", Russian)}</time>";
    }

    private void AppendArchive(StringBuilder html)
    {
        html.AppendLine("<nav aria-label=\"Архив по датам\"><b>Архив</b>");
        foreach (var day in _days)
        {
            var label = day.Key.ToString("d MMM yyyy", Russian);
            html.AppendLine($"<a href=\"#day-{day.Key:O}\">{label}</a>");
        }

        html.AppendLine("</nav>");
    }
}
