using System.Globalization;
using DigestTool.Core;

namespace DigestTool.Storage;

public sealed class JsonArchive(string root) : IArchiveStore
{
    private readonly string _pending = Path.Combine(root, "Pending.json");
    private readonly string _history = Path.Combine(root, "History.json");
    private readonly string _sources = Path.Combine(root, "Sources.json");
    private readonly string _issues = Path.Combine(root, "Issues");
    private readonly string _transaction = Path.Combine(root, "Commit.json");

    public Archive Load()
    {
        if (File.Exists(_transaction))
        {
            Commit(JsonFiles.Read<Archive>(_transaction));
        }

        return ReadSnapshot();
    }

    public Archive ReadSnapshot()
    {
        var archive = ReadFiles();
        archive.NumberIssues();
        return archive;
    }

    private Archive ReadFiles()
    {
        if (File.Exists(_transaction))
        {
            return JsonFiles.Read<Archive>(_transaction);
        }

        if (!File.Exists(_pending) && !File.Exists(_history) && !File.Exists(_sources) &&
            !Directory.Exists(_issues))
        {
            return new();
        }

        return new()
        {
            Pending = JsonFiles.Read<List<ContentItem>>(_pending),
            History = JsonFiles.Read<List<HistoryEntry>>(_history),
            Report = JsonFiles.Read<RunReport>(_sources),
            Issues = IssueFiles().Select(ReadIssue).OrderBy(issue => issue.Date).ToList()
        };
    }

    public void Save(Archive archive)
    {
        JsonFiles.Write(_transaction, archive);
        Commit(archive);
    }

    private void WriteIssues(IReadOnlyList<DigestIssue> issues)
    {
        var paths = new HashSet<string>();
        foreach (var issue in issues)
        {
            var path = Path.Combine(_issues, FileName(issue.Date));
            paths.Add(path);
            JsonFiles.Write(path, issue);
        }

        foreach (var path in IssueFiles().Where(path => !paths.Contains(path)))
        {
            File.Delete(path);
        }
    }

    private void Commit(Archive archive)
    {
        JsonFiles.Write(_pending, archive.Pending);
        JsonFiles.Write(_history, archive.History);
        JsonFiles.Write(_sources, archive.Report);
        WriteIssues(archive.Issues);
        File.Delete(_transaction);
    }

    private IEnumerable<string> IssueFiles()
    {
        if (!Directory.Exists(_issues))
        {
            return [];
        }

        return Directory.EnumerateFiles(_issues, "????-??-??.json").Where(path =>
            DateOnly.TryParseExact(Path.GetFileNameWithoutExtension(path), "yyyy-MM-dd",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out _));
    }

    private static DigestIssue ReadIssue(string path)
    {
        var issue = JsonFiles.Read<DigestIssue>(path);
        if (issue.Mode != RunMode.Live || Path.GetFileName(path) != FileName(issue.Date))
        {
            throw new InvalidDataException("Unexpected mode or date in the live archive.");
        }

        return issue;
    }

    private static string FileName(DateOnly date)
    {
        return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".json";
    }
}
