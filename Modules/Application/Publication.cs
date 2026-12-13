using DigestTool.Core;

namespace DigestTool.Application;

internal static class Publication
{
    public static EditorialInput NextBatch(Archive archive, int batchSize)
    {
        var pending = archive.Pending.Take(batchSize).ToList();
        var threads = pending.Where(item => item.ThreadId != null)
            .Select(item => (item.Source, item.ThreadId)).ToHashSet();
        var context = archive.History.Select(entry => entry.Tracked).OfType<ContentItem>()
            .Where(item => item.Material == MaterialKind.Discussion)
            .Where(item => threads.Contains((item.Source, item.ExternalId)))
            .DistinctBy(item => item.Id)
            .ToList();
        return new(pending, context);
    }

    public static void Apply(Archive archive, EditorialInput input, EditorialResult result, DateOnly date)
    {
        var cards = CardValidation.Validate(input, result.Output, result.Model);
        if (cards.Count > 0)
        {
            var issue = archive.Issues.FirstOrDefault(issue => issue.Date == date);
            var combined = (issue?.Cards ?? []).Concat(cards)
                .GroupBy(card => ContentText.Normalize(card.Topic))
                .Select(MergeTopic).ToList();
            archive.Issues.RemoveAll(issue => issue.Date == date);
            var number = issue?.Number ?? archive.Report.LastIssueNumber + 1;
            archive.Issues.Add(new(date, RunMode.Live, combined, number));
            archive.Report = archive.Report with { LastIssueNumber = Math.Max(archive.Report.LastIssueNumber, number) };
        }

        archive.History.AddRange(input.Pending.Select(HistoryEntry.From));
        archive.Pending.RemoveRange(0, input.Pending.Count);
        archive.Report = archive.Report with { Published = cards.Count, EditorError = null, RetryAt = null };
    }

    private static DigestCard MergeTopic(IGrouping<string, DigestCard> group)
    {
        var latest = group.Last();
        return latest with
        {
            Summary = string.Join(" ", group.Select(card => card.Summary).Distinct()),
            Evidence = group.SelectMany(card => card.Evidence).DistinctBy(link => link.Id).ToList(),
            Claims = group.SelectMany(card => card.Claims).DistinctBy(claim => claim.Text).ToList()
        };
    }
}
