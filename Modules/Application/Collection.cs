using DigestTool.Core;
using DigestTool.Core.Filtering;

namespace DigestTool.Application;

public sealed record SourceBatch(
    IReadOnlyList<SourceCheck> Checks,
    IReadOnlyList<ContentItem> Items,
    IReadOnlySet<string> Removed);

public sealed class Collection(
    DigestSettings settings,
    IReadOnlyList<IContentSource> sources,
    Action<string> log,
    bool verbose)
{
    public async Task RunAsync(Archive archive, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var batch = await CheckAsync(archive, now, cancellationToken);
        archive.Prune(now, batch.Removed);
        var items = batch.Items.Where(item => !batch.Removed.Contains(item.Id) &&
            (item.ExpiresAt == null || item.ExpiresAt > now)).ToList();
        var selections = new PublicationFilter(settings).Select(archive, items);
        LogSelections(selections);
        archive.Report = new(now, batch.Checks,
            EditorError: archive.Pending.Count > 0 ? archive.Report.EditorError : null,
            RetryAt: archive.Report.RetryAt,
            LastIssueNumber: archive.Report.LastIssueNumber,
            NewItems: selections.Count(selection => selection.Decision == Decision.Accepted));
    }

    public async Task<SourceBatch> CheckAsync(Archive archive, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var checks = new List<SourceCheck>();
        var items = new List<ContentItem>();
        var removed = new HashSet<string>();
        foreach (var source in sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var previous = archive.Report.Checks.FirstOrDefault(check => check.Name == source.Name);
            var result = await ReadAsync(source, archive, previous, now, cancellationToken);
            var lastSuccess = result.State == SourceState.Checked ? now : previous?.LastSuccessfulAt;
            var check = new SourceCheck(source.Name, result.State, result.Items.Count,
                lastSuccess, result.RetryAt, result.Reason);
            checks.Add(check);
            items.AddRange(result.Items);
            removed.UnionWith(result.RemovedIds ?? []);
            log($"[Sources] {Describe(check)}");
        }

        return new(checks, items, removed);
    }

    private async Task<SourceResult> ReadAsync(
        IContentSource source,
        Archive archive,
        SourceCheck? previous,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (!settings.Sources.TryGetValue(source.Kind, out var options) || !options.Enabled)
        {
            return new(SourceState.Disabled, []);
        }

        if (previous?.RetryAt > now)
        {
            return new(SourceState.RateLimited, [], RetryAt: previous.RetryAt, Reason: "Retry deferred");
        }

        if (verbose)
        {
            log($"[Sources] Checking {source.Name}");
        }

        var since = previous?.LastSuccessfulAt?.AddHours(-1) ?? now.AddDays(-7);
        var tracked = archive.Tracked().Where(item => item.Source == source.Kind).ToList();
        try
        {
            return await source.CollectAsync(new(settings, now, since, tracked), cancellationToken);
        }
        catch (IntegrationException exception)
        {
            var state = exception.State switch
            {
                ConnectionState.RateLimited => SourceState.RateLimited,
                ConnectionState.SetupRequired => SourceState.SetupRequired,
                _ => SourceState.Unavailable
            };
            return new(state, [], RetryAt: exception.RetryAt, Reason: exception.Message);
        }
    }

    public static string Describe(SourceCheck check)
    {
        var reason = check.Reason == null ? "" : $" · {check.Reason}";
        var retry = check.RetryAt == null ? "" : $" · retry after {check.RetryAt:u}";
        return $"{check.Name} · {check.State} · {check.Found} found{reason}{retry}";
    }

    private void LogSelections(IReadOnlyList<Selection> selections)
    {
        foreach (var group in selections.GroupBy(selection => selection.Decision))
        {
            log($"[Filtering] {group.Key} · {group.Count()}");
            if (!verbose && group.Key != Decision.Accepted)
            {
                continue;
            }

            foreach (var selection in group)
            {
                var item = selection.Item;
                var label = item.Source is SourceKind.Reddit or SourceKind.X
                    ? item.Material.ToString()
                    : ContentText.Redact(item.Title, 110);
                var safeLabel = new string(label.Where(character => !char.IsControl(character)).ToArray());
                log($"  {item.Source} · {item.Fingerprint[..8]} · {safeLabel}");
            }
        }
    }
}
