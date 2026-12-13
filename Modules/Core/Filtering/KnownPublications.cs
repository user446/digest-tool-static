namespace DigestTool.Core.Filtering;

internal sealed class KnownPublications
{
    private readonly HashSet<string> _ids = [];
    private readonly HashSet<string> _urls = [];
    private readonly HashSet<string> _fingerprints = [];

    public KnownPublications(IEnumerable<HistoryEntry> history)
    {
        foreach (var item in history)
        {
            Remember(item.Id, item.UrlKey, item.Fingerprint);
        }
    }

    public bool Include(ContentItem item)
    {
        var url = ContentText.UrlKey(item.Url);
        var fingerprint = item.Fingerprint;
        if (_ids.Contains(item.Id) || _urls.Contains(url) || _fingerprints.Contains(fingerprint))
        {
            return false;
        }

        Remember(item.Id, url, fingerprint);
        return true;
    }

    private void Remember(string id, string url, string fingerprint)
    {
        _ids.Add(id);
        _urls.Add(url);
        _fingerprints.Add(fingerprint);
    }
}
