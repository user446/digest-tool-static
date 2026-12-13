using DigestTool.Core;

namespace DigestTool.Application;

public sealed class DigestRun(IArchiveStore store, TimeProvider clock, Action<string> log)
{
    public async Task<Archive> ExecuteAsync(
        Collection? collection,
        IDigestEditor? editor,
        CancellationToken cancellationToken = default,
        bool retry = false)
    {
        var now = clock.GetUtcNow();
        var archive = store.Load();
        archive.Prune(now, new HashSet<string>());
        if (collection != null)
        {
            await collection.RunAsync(archive, now, cancellationToken);
        }
        else if (editor != null)
        {
            var empty = archive.Pending.Count == 0;
            archive.Report = archive.Report with
            {
                EmptyQueueCheck = empty,
                Published = 0,
                EditorError = empty ? null : archive.Report.EditorError
            };
        }

        store.Save(archive);
        log($"[Queue] {archive.Pending.Count} pending");
        if (archive.Pending.Count == 0)
        {
            if (collection != null)
            {
                log(archive.Report.Complete()
                    ? "[Sources] No new publications."
                    : "[Sources] Coverage incomplete. See source status.");
            }

            return archive;
        }

        if (editor != null)
        {
            await EditAsync(archive, editor, retry, cancellationToken);
            store.Save(archive);
        }

        return archive;
    }

    private async Task EditAsync(
        Archive archive,
        IDigestEditor editor,
        bool retry,
        CancellationToken cancellationToken)
    {
        if (archive.Report.RetryAt > clock.GetUtcNow())
        {
            var reason = archive.Report.EditorError ?? "Retry deferred";
            log("[OpenRouter] Retry deferred. No request sent.");
            Failed(archive, reason, archive.Report.RetryAt);
            return;
        }

        if (!editor.HasKey)
        {
            Failed(archive, "Missing OPENROUTER_API_KEY", null);
            return;
        }

        var input = Publication.NextBatch(archive, editor.BatchSize);
        try
        {
            var result = await RequestAsync(archive, editor, input, retry, cancellationToken);
            Publication.Apply(archive, input, result, DigestTime.Day(clock.GetUtcNow()));
            LogResult(result, archive.Pending.Count);
        }
        catch (IntegrationException exception)
        {
            Failed(archive, exception.Message, exception.RetryAt);
        }
    }

    private async Task<EditorialResult> RequestAsync(
        Archive archive,
        IDigestEditor editor,
        EditorialInput input,
        bool retry,
        CancellationToken cancellationToken)
    {
        log($"[OpenRouter] {editor.Model} · request 1 · {input.Pending.Count} publications");
        try
        {
            return await editor.SummarizeAsync(input, cancellationToken);
        }
        catch (IntegrationException error) when (retry && error.State == ConnectionState.RateLimited)
        {
            var retryAt = error.RetryAt ?? clock.GetUtcNow().AddMinutes(1);
            Failed(archive, error.Message, retryAt);
            store.Save(archive);
            var delay = retryAt - clock.GetUtcNow();
            if (delay > TimeSpan.Zero)
            {
                await Task.Delay(delay, clock, cancellationToken);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        log($"[OpenRouter] {editor.Model} · request 2 · final attempt · {input.Pending.Count} publications");
        return await editor.SummarizeAsync(input, cancellationToken);
    }

    private void LogResult(EditorialResult result, int remaining)
    {
        var input = result.InputTokens?.ToString() ?? "unknown";
        var output = result.OutputTokens?.ToString() ?? "unknown";
        log($"[OpenRouter] {result.Model} · input tokens {input} · output tokens {output}");
        log($"[Publication] {result.Output.Cards.Count} cards · {result.Output.SkippedIds.Count} skipped · {remaining} pending");
    }

    private void Failed(Archive archive, string reason, DateTimeOffset? retryAt)
    {
        archive.Report = archive.Report with { Published = 0, EditorError = reason, RetryAt = retryAt };
        var retry = retryAt.HasValue ? $" Retry after {retryAt:u}." : "";
        log($"[OpenRouter] {reason}.{retry} Queue retained.");
    }
}
