namespace DigestTool.Core;

public sealed record CardDraft(
    string Topic,
    string Title,
    string Summary,
    IReadOnlyList<string> EvidenceIds,
    IReadOnlyList<DigestClaim> Claims);

public sealed record DigestCard(
    string Topic,
    string Title,
    string Summary,
    IReadOnlyList<Evidence> Evidence,
    IReadOnlyList<DigestClaim> Claims,
    string? Model);

public sealed record DigestIssue(
    DateOnly Date,
    RunMode Mode,
    IReadOnlyList<DigestCard> Cards,
    int Number = 0)
{
    public static IReadOnlyList<DigestIssue> WithNumbers(IReadOnlyList<DigestIssue> issues, int lastNumber = 0)
    {
        if (issues.All(issue => issue.Number > 0))
        {
            return issues;
        }

        var reserved = issues.Select(issue => issue.Number).ToHashSet();
        var numbered = new List<DigestIssue>(issues.Count);
        foreach (var issue in issues.OrderBy(issue => issue.Date))
        {
            if (issue.Number > 0)
            {
                lastNumber = Math.Max(lastNumber, issue.Number);
                numbered.Add(issue);
                continue;
            }

            do
            {
                lastNumber++;
            }
            while (reserved.Contains(lastNumber));
            numbered.Add(issue with { Number = lastNumber });
        }

        return numbered;
    }
}

public sealed record EditorialInput(
    IReadOnlyList<ContentItem> Pending,
    IReadOnlyList<ContentItem> Context);

public sealed record EditorialOutput(
    IReadOnlyList<CardDraft> Cards,
    IReadOnlyList<string> SkippedIds);

public sealed record EditorialResult(
    EditorialOutput Output,
    string Model,
    int? InputTokens = null,
    int? OutputTokens = null);

public interface IDigestEditor
{
    string Model { get; }
    int BatchSize { get; }
    bool HasKey { get; }

    Task<EditorialResult> SummarizeAsync(EditorialInput input, CancellationToken cancellationToken);
}
