using DigestTool.Core;
using DigestTool.Demo;
using DigestTool.Storage;

namespace DigestTool.Tests;

public sealed class ArchiveTests
{
    [Fact]
    public void OlderIssuesDoNotReuseAnExistingNumberOrResetTheCounter()
    {
        using var data = new TestData();
        var demo = SavedIssues.Read();
        var archive = new Archive
        {
            Issues =
            [
                demo[0] with { Mode = RunMode.Live, Number = 0 },
                demo[1] with { Mode = RunMode.Live, Number = 1 }
            ]
        };
        data.Store.Save(archive);
        var restored = data.Store.Load();
        Assert.Equal([2, 1], restored.Issues.Select(issue => issue.Number));
        Assert.Equal(2, restored.Report.LastIssueNumber);
        restored.Issues.RemoveAt(0);
        data.Store.Save(restored);
        Assert.Equal(2, data.Store.Load().Report.LastIssueNumber);
    }

    [Fact]
    public void SavedKeysSurviveRestartAndEnvironmentOverridesStayOutOfTheFile()
    {
        using var data = new TestData();
        var directory = Path.Combine(data.Folder, "Private");
        var keys = new ApiKeys(directory, _ => null);
        keys.Set("OPENROUTER_API_KEY", "saved-token");
        keys.Set("YOUTUBE_API_KEY", "video-token");
        var restarted = new ApiKeys(directory, name => name == "OPENROUTER_API_KEY" ? "temporary-token" : null);
        Assert.Equal("temporary-token", restarted.Get("OPENROUTER_API_KEY"));
        Assert.Equal("video-token", restarted.Get("YOUTUBE_API_KEY"));
        Assert.Throws<InvalidDataException>(() => restarted.Set("YOUTUBE_API_KEY", "bad\nvalue"));
        Assert.True(restarted.Remove("YOUTUBE_API_KEY"));
        Assert.DoesNotContain("temporary-token", File.ReadAllText(keys.FilePath));
        Assert.Equal("saved-token", keys.Get("OPENROUTER_API_KEY"));
        Assert.Null(keys.Get("YOUTUBE_API_KEY"));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(keys.FilePath));
            File.SetUnixFileMode(keys.FilePath, UnixFileMode.UserRead | UnixFileMode.OtherRead);
            Assert.Throws<InvalidDataException>(() => keys.Get("OPENROUTER_API_KEY"));
        }
    }

    [Fact]
    public void InterruptedSaveCanResumeAndMalformedDataIsNeverReplacedWithAnEmptyQueue()
    {
        using var data = new TestData();
        var folder = Directory.CreateTempSubdirectory("digest-recovery-");
        try
        {
            var store = new JsonArchive(folder.FullName);
            var archive = store.Load();
            archive.Pending.Add(data.Item("saved"));
            var pending = Path.Combine(folder.FullName, "Pending.json");
            Directory.CreateDirectory(pending);
            var failure = Record.Exception(() => store.Save(archive));
            Assert.True(failure is IOException or UnauthorizedAccessException);
            Assert.Equal("saved", Assert.Single(store.ReadSnapshot().Pending).ExternalId);
            Assert.True(File.Exists(Path.Combine(folder.FullName, "Commit.json")));
            Directory.Delete(pending);
            Assert.Equal("saved", Assert.Single(store.Load().Pending).ExternalId);

            File.WriteAllText(pending, "[");
            Assert.Throws<InvalidDataException>(() => store.Load());
            Assert.Equal("[", File.ReadAllText(pending));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
