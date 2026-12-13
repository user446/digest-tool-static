using DigestTool.Application;
using DigestTool.Core;
using DigestTool.Demo;
using DigestTool.Presentation;
using DigestTool.Storage;

namespace DigestTool.CLI;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, signal) =>
        {
            signal.Cancel = true;
            stop.Cancel();
        };

        try
        {
            return await ExecuteAsync(Command.Parse(args), stop.Token);
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("Cancelled.");
            return 130;
        }
        catch (InvalidDataException error)
        {
            Console.Error.WriteLine(error.Message);
        }
        catch (IntegrationException error)
        {
            Console.Error.WriteLine($"[Validation] {error.Message}");
        }
        catch (FileNotFoundException error)
        {
            Console.Error.WriteLine($"Missing file {Path.GetFileName(error.FileName)}. Check configuration and archive.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[Files] {error.GetType().Name}. Check permissions, disk space and concurrent runs.");
        }

        return 2;
    }

    private static async Task<int> ExecuteAsync(Command command, CancellationToken cancellationToken)
    {
        if (command.Name == "help")
        {
            Console.WriteLine(Command.Usage);
            return 0;
        }

        if (command.Name is "keys" or "set" or "remove")
        {
            await KeyCommands.ExecuteAsync(command, ApiKeys.ForCurrentUser(), cancellationToken);
            return 0;
        }

        var root = ProjectRoot();
        var data = Path.Combine(root, "Data");
        var store = new JsonArchive(Path.Combine(data, "Live"));
        var configuration = new ConfigurationFiles(Path.Combine(root, "Configuration"));
        if (command.Name == "models")
        {
            return ModelCommands.Execute(configuration.Models, command.ModelFile);
        }

        if (command.Name == "status")
        {
            return await Status.ShowAsync(configuration, store.ReadSnapshot(), command.Live, cancellationToken);
        }

        Directory.CreateDirectory(data);
        using var exclusive = File.Open(Path.Combine(data, "Run.lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);

        if (command.Name is "demo" or "render")
        {
            RenderOffline(root, store, command.Name == "demo");
            return 0;
        }

        using var services = new LiveServices(configuration, ApiKeys.ForCurrentUser());
        return await RunLiveAsync(root, store, services, command, cancellationToken);
    }

    private static void RenderOffline(string root, JsonArchive store, bool demo)
    {
        if (demo)
        {
            var issues = SavedIssues.Read();
            Console.WriteLine($"[Demo] {issues.Count} saved issues · {issues.Sum(issue => issue.Cards.Count)} cards · offline");
            WritePreview(root, Preview.Demo(issues));
            return;
        }

        var archive = store.Load();
        if (archive.Prune(DateTimeOffset.UtcNow, new HashSet<string>()))
        {
            store.Save(archive);
        }

        WritePreview(root, Preview.Live(archive));
    }

    private static async Task<int> RunLiveAsync(
        string root,
        JsonArchive store,
        LiveServices services,
        Command command,
        CancellationToken cancellationToken)
    {
        var collection = command.PendingOnly ? null : services.Collection(command.Verbose);
        var editor = command.Name == "run" ? services.Editor() : null;
        var runner = new DigestRun(store, TimeProvider.System, Console.WriteLine);
        var result = await runner.ExecuteAsync(collection, editor, cancellationToken, command.Retry);
        if (command.Name == "run")
        {
            WritePreview(root, Preview.Live(result));
            if (result.Report.EditorError != null)
            {
                if (editor is { HasKey: false })
                {
                    Console.Error.WriteLine("Choose option 3 in ./digest.sh or use keys set openrouter followed by run --pending-only.");
                }

                return 4;
            }
        }

        if (!command.PendingOnly && !result.Report.Checks.Any(check =>
            check.State is SourceState.Checked or SourceState.Partial))
        {
            return 3;
        }

        return 0;
    }

    private static void WritePreview(string root, string html)
    {
        var path = Path.Combine(root, "Build", "Site", "index.html");
        JsonFiles.WriteText(path, html);
        Console.WriteLine($"[Preview] {new Uri(path).AbsoluteUri}");
    }

    private static string ProjectRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "DigestTool.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidDataException("Run this command from the DigestTool source checkout.");
    }
}
