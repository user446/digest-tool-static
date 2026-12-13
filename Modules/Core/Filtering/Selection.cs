using DigestTool.Core.Networking;

namespace DigestTool.Core.Filtering;

public enum Decision
{
    Accepted,
    Retained,
    Unrelated,
    Official,
    Repost,
    Mirror,
    Duplicate,
    Insufficient,
    Invalid
}

public sealed record Selection(ContentItem Item, Decision Decision);

public sealed class PublicationFilter(DigestSettings settings)
{
    private readonly ContentFilter _filter = new(settings);

    public IReadOnlyList<Selection> Select(Archive archive, IReadOnlyList<ContentItem> items)
    {
        var previous = archive.Pending.Count;
        var all = archive.Pending.Concat(items).ToList();
        var official = all.Where(item => _filter.IsOfficial(item) || item.IsRepost).ToList();
        var suppressed = official.Select(item => item.Fingerprint).ToHashSet();
        var known = new KnownPublications(archive.History);
        var threads = all.Concat(archive.Tracked())
            .Where(item => item.Material == MaterialKind.Discussion && _filter.IsRelevant(item))
            .Select(item => (item.Source, item.ThreadId ?? item.ExternalId))
            .ToHashSet();

        archive.Pending.Clear();
        var selections = new List<Selection>();
        foreach (var item in all)
        {
            var relevantThread = item.ThreadId != null && threads.Contains((item.Source, item.ThreadId));
            var decision = Classify(item, relevantThread, suppressed, known);
            if (decision == Decision.Accepted)
            {
                archive.Pending.Add(item);
                if (selections.Count < previous)
                {
                    decision = Decision.Retained;
                }
            }

            selections.Add(new(item, decision));
        }

        foreach (var item in official.Where(item => PublicWebAddress.TrySourceLink(item.Url, out _))
                     .DistinctBy(item => item.Id))
        {
            if (!archive.History.Any(entry => entry.Id == item.Id))
            {
                archive.History.Add(HistoryEntry.From(item) with { Tracked = null });
            }
        }

        return selections;
    }

    private Decision Classify(
        ContentItem item,
        bool relevantThread,
        HashSet<string> suppressed,
        KnownPublications known)
    {
        if (string.IsNullOrWhiteSpace(item.ExternalId) || string.IsNullOrWhiteSpace(item.Title) ||
            !PublicWebAddress.TrySourceLink(item.Url, out _) ||
            item.ThreadUrl != null && !PublicWebAddress.TrySourceLink(item.ThreadUrl, out _))
        {
            return Decision.Invalid;
        }

        if (_filter.IsOfficial(item))
        {
            return Decision.Official;
        }

        if (item.IsRepost || !_filter.IsAllowed(item))
        {
            return Decision.Repost;
        }

        if (!_filter.IsRelevant(item, relevantThread))
        {
            return Decision.Unrelated;
        }

        if (item.Material == MaterialKind.Reply && ContentText.Normalize(item.Text).Length < 18)
        {
            return Decision.Insufficient;
        }

        if (suppressed.Contains(item.Fingerprint))
        {
            return Decision.Mirror;
        }

        return known.Include(item) ? Decision.Accepted : Decision.Duplicate;
    }
}
