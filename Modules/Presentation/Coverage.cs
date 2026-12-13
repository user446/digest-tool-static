using System.Text;
using DigestTool.Core;
using static System.Net.WebUtility;

namespace DigestTool.Presentation;

internal static class Coverage
{
    public static string Render(RunReport report, int pending)
    {
        var html = new StringBuilder();
        if (report.CheckedAt is { } time)
        {
            var stamp = FormattableString.Invariant($"{DigestTime.Moscow(time):dd.MM.yyyy · HH:mm}");
            html.AppendLine($"<p class=\"check-time\">Проверка {stamp}</p>");
        }

        AppendSourceResult(html, report, pending);
        AppendEditorResult(html, report, pending);
        if (report.Checks.Count > 0)
        {
            html.AppendLine("<ul>");
            foreach (var check in report.Checks)
            {
                var label = DisplayName(check.Name);
                var detail = check.State == SourceState.Checked ? " · " + check.Found : "";
                html.AppendLine($"<li class=\"{check.State}\"><b>{HtmlEncode(label)}</b><span>{Label(check.State)}{detail}</span></li>");
            }

            html.AppendLine("</ul>");
        }

        return html.ToString();
    }

    private static void AppendSourceResult(StringBuilder html, RunReport report, int pending)
    {
        if (report.EmptyQueueCheck)
        {
            html.AppendLine("<p>Очередь пуста. Источники повторно не проверялись.</p>");
        }
        else if (report.CheckedAt == null)
        {
            html.AppendLine("<p>Источники ещё не проверялись.</p>");
        }
        else if (pending == 0 && report.Published == 0 && report.NewItems is null or 0)
        {
            if (report.Complete())
            {
                html.AppendLine("<p>Новых публикаций нет.</p>");
            }
            else if (report.Checks.Any(check => check.State == SourceState.Checked))
            {
                html.AppendLine("<p>В проверенных источниках новых публикаций нет. Проверка неполная.</p>");
            }
            else
            {
                html.AppendLine("<p>Проверка не завершена. Показаны сохранённые материалы.</p>");
            }
        }
    }

    private static void AppendEditorResult(StringBuilder html, RunReport report, int pending)
    {
        if (report.EditorError != null && pending > 0)
        {
            var error = EditorMessage(report.EditorError);
            html.AppendLine($"<p class=\"warning\">{error} Очередь сохранена.</p>");
            if (report.RetryAt is { } retry)
            {
                var stamp = FormattableString.Invariant($"{DigestTime.Moscow(retry):dd.MM.yyyy HH:mm}");
                html.AppendLine($"<p>Повтор после {stamp}.</p>");
            }
        }
        else if (report.Published > 0 && !report.EmptyQueueCheck)
        {
            html.AppendLine($"<p>Добавлено карточек · {report.Published}</p>");
        }
        else if (report.NewItems > 0 && pending == 0 && !report.EmptyQueueCheck)
        {
            html.AppendLine("<p>Новых материалов для выпуска нет.</p>");
        }

        if (pending > 0)
        {
            html.AppendLine($"<p>Ожидают обработки · {pending}</p>");
        }
    }

    private static string EditorMessage(string error)
    {
        if (error.StartsWith("429", StringComparison.Ordinal))
        {
            return "OpenRouter временно ограничил запросы.";
        }

        return error.StartsWith("Missing OPENROUTER_API_KEY", StringComparison.Ordinal)
            ? "Для создания выпуска нужен ключ OpenRouter."
            : "Не удалось обновить выпуск через OpenRouter.";
    }

    private static string DisplayName(string name)
    {
        var parts = name.Split(' ');
        return parts.Length >= 2 && parts[0] == "Web" ? parts[1] : name;
    }

    private static string Label(SourceState state) => state switch
    {
        SourceState.Checked => "Проверено",
        SourceState.Disabled => "Отключено",
        SourceState.Partial => "Проверено частично",
        SourceState.RateLimited => "Лимит запросов",
        SourceState.SetupRequired => "Нужны настройки доступа",
        _ => "Не удалось проверить"
    };
}
