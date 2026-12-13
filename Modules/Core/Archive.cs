namespace DigestTool.Core;

public sealed record HistoryEntry(
    string Id,
    string UrlKey,
    string Fingerprint,
    DateTimeOffset? ExpiresAt,
    ContentItem? Tracked)
{
    public static HistoryEntry From(ContentItem item)
    {
        var tracked = item.Material == MaterialKind.Discussion
            ? item with { Text = ContentText.Compact(item.Text, 800) }
            : item with { Text = "", Author = "", AuthorId = null, Title = "", OriginalUrl = null };

        return new(item.Id, ContentText.UrlKey(item.Url), item.Fingerprint, item.ExpiresAt, tracked);
    }
}

public sealed record RunReport(
    DateTimeOffset? CheckedAt,
    IReadOnlyList<SourceCheck> Checks,
    int Published = 0,
    string? EditorError = null,
    DateTimeOffset? RetryAt = null,
    int LastIssueNumber = 0,
    int? NewItems = null,
    bool EmptyQueueCheck = false)
{
    public bool Complete()
    {
        return Checks.Any(check => check.State == SourceState.Checked) &&
            Checks.All(check => check.State is SourceState.Disabled or SourceState.Checked);
    }
}

public sealed class Archive
{
    public List<ContentItem> Pending { get; init; } = [];
    public List<HistoryEntry> History { get; init; } = [];
    public List<DigestIssue> Issues { get; init; } = [];
    public RunReport Report { get; set; } = new(null, []);

    public void NumberIssues()
    {
        var numbered = DigestIssue.WithNumbers(Issues, Report.LastIssueNumber);
        if (!ReferenceEquals(numbered, Issues))
        {
            Issues.Clear();
            Issues.AddRange(numbered);
        }

        var last = Issues.Select(issue => issue.Number).Append(Report.LastIssueNumber).Max();
        Report = Report with { LastIssueNumber = last };
    }

    public IEnumerable<ContentItem> Tracked()
    {
        return Pending.Concat(History.Select(entry => entry.Tracked).OfType<ContentItem>());
    }

    public bool Prune(DateTimeOffset now, IReadOnlySet<string> removed)
    {
        var count = Pending.RemoveAll(item => item.ExpiresAt <= now || removed.Contains(item.Id));
        count += History.RemoveAll(item => item.ExpiresAt <= now || removed.Contains(item.Id));
        for (var index = Issues.Count - 1; index >= 0; index--)
        {
            var issue = Issues[index];
            var cards = issue.Cards.Where(card => !card.Evidence.Any(link =>
                link.ExpiresAt <= now || removed.Contains(link.Id))).ToList();
            if (cards.Count == 0)
            {
                Issues.RemoveAt(index);
                count++;
            }
            else if (cards.Count != issue.Cards.Count)
            {
                Issues[index] = issue with { Cards = cards };
                count++;
            }
        }

        return count > 0;
    }
}

public interface IArchiveStore
{
    Archive Load();
    void Save(Archive archive);
}
