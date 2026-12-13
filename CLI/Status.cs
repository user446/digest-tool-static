using DigestTool.Application;
using DigestTool.Core;
using DigestTool.Intelligence;
using DigestTool.Storage;

namespace DigestTool.CLI;

internal static class Status
{
    public static async Task<int> ShowAsync(
        ConfigurationFiles configuration,
        Archive archive,
        bool live,
        CancellationToken cancellationToken)
    {
        var keys = ApiKeys.ForCurrentUser();
        KeyCommands.List(keys);
        using var services = new LiveServices(configuration, keys);
        var editor = services.Editor();
        Console.WriteLine($"[OpenRouter] {editor.Model} · {editor.RequestName} · batch size {editor.BatchSize}");
        ShowArchive(archive);
        if (!live)
        {
            ShowSaved(archive.Report);
            return 0;
        }

        Console.WriteLine("[Live] Checking services. Source requests use quota. No generation or archive changes.");
        var sources = services.Collection(verbose: true);
        var editorExitCode = await CheckEditorAsync(editor, archive.Report.RetryAt, cancellationToken);
        var batch = await sources.CheckAsync(archive, DateTimeOffset.UtcNow, cancellationToken);
        var sourceExitCode = Summarize(batch.Checks);
        return editorExitCode != 0 ? editorExitCode : sourceExitCode;
    }

    private static void ShowArchive(Archive archive)
    {
        Console.WriteLine($"[Archive] Issues {archive.Issues.Count} · pending {archive.Pending.Count}");
        if (archive.Issues.LastOrDefault() is { } latest)
        {
            Console.WriteLine($"[Archive] Latest issue №{latest.Number} · {latest.Date:O} · cards {latest.Cards.Count}");
        }
    }

    private static int Summarize(IReadOnlyList<SourceCheck> checks)
    {
        var enabled = checks.Count(check => check.State != SourceState.Disabled);
        var complete = checks.Count(check => check.State == SourceState.Checked);
        var partial = checks.Count(check => check.State == SourceState.Partial);
        var other = enabled - complete - partial;
        Console.WriteLine($"[Live] Sources enabled {enabled} · checked {complete} · partial {partial} · skipped or failed {other}");
        return complete + partial > 0 ? 0 : 3;
    }

    private static void ShowSaved(RunReport report)
    {
        var time = report.CheckedAt?.ToString("u") ?? "never";
        Console.WriteLine($"[Saved] Last source check · {time} · offline");
        foreach (var check in report.Checks)
        {
            Console.WriteLine($"[Saved] {Collection.Describe(check)}");
        }

        if (report.EditorError != null)
        {
            Console.WriteLine($"[Saved] OpenRouter · {report.EditorError}");
        }

        if (report.RetryAt is { } retry)
        {
            Console.WriteLine($"[Saved] OpenRouter · retry after {retry:u}");
        }
    }

    private static async Task<int> CheckEditorAsync(
        OpenRouterEditor editor,
        DateTimeOffset? retryAt,
        CancellationToken cancellationToken)
    {
        if (!editor.HasKey)
        {
            Console.WriteLine("[OpenRouter] Skipped · missing key. Use keys set openrouter.");
            return 0;
        }

        if (retryAt > DateTimeOffset.UtcNow)
        {
            Console.WriteLine($"[OpenRouter] Deferred · retry after {retryAt:u}");
            return 4;
        }

        try
        {
            var remaining = await editor.CheckAccessAsync(cancellationToken);
            var quota = remaining.HasValue ? $" · {remaining} daily free requests left" : "";
            Console.WriteLine($"[OpenRouter] Key accepted{quota}");
            return 0;
        }
        catch (IntegrationException error)
        {
            var retry = error.RetryAt.HasValue ? $" · retry after {error.RetryAt:u}" : "";
            Console.WriteLine($"[OpenRouter] {error.Message}{retry}");
            return 4;
        }
    }
}
