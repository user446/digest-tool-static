namespace DigestTool.CLI;

internal sealed record Command(
    string Name,
    bool Verbose = false,
    bool PendingOnly = false,
    bool Retry = false,
    bool Live = false,
    string? Key = null,
    string? ModelFile = null)
{
    public const string Usage = """
        Butcher Hero Digest
        Run ./digest.sh <command> or dotnet run --project CLI -- <command>

          keys list             Show credential names and where each is set
          keys set <name>       Add or replace a local key using hidden input
          keys remove <name>    Remove a saved key
          models list           Validate local cURL templates and show the active model
          models use <name>     Select a template from Configuration/Models
          status                Show configuration, queue and last checks offline
          status --live         Check services now. Uses source quotas. No AI generation or archive writes.
          demo                  Render four example cards from two issues offline
          collect               Collect sources without AI
          run                   Collect and edit one batch
          run --pending-only    Edit one saved batch
          run [--pending-only] --retry
                                Retry the same batch once after an OpenRouter 429
          render                Render the saved publication archive offline

        Key names include openrouter, youtube, reddit-client-id, reddit-refresh-token and x.
        Model names are file names with or without the .curl suffix.
        Local keys are plain text in your user profile. Environment variables take priority.
        Append --verbose for additional source progress and filtering decisions.
        """;

    public static Command Parse(string[] args)
    {
        if (args is [] or ["help"] or ["--help"] or ["-h"])
        {
            return new("help");
        }

        if (args[0] == "keys")
        {
            return args switch
            {
                ["keys"] or ["keys", "list"] => new("keys"),
                ["keys", "set" or "add", var key] => new("set", Key: KeyCommands.Resolve(key)),
                ["keys", "remove", var key] => new("remove", Key: KeyCommands.Resolve(key)),
                _ => throw new InvalidDataException("Use keys list, keys set <name> or keys remove <name>. Never pass a value as an argument.")
            };
        }

        if (args is ["models"] or ["models", "list"])
        {
            return new("models");
        }

        if (args is ["models", "use", var file])
        {
            return new("models", ModelFile: file);
        }

        if (args is ["status"] or ["status", "--live"])
        {
            return new("status", Live: args.Length == 2);
        }

        var name = args[0];
        if (args is ["run", "--", "pending-only", .. var options])
        {
            args = ["run", "--pending-only", .. options];
        }

        var pendingOnly = args.Contains("--pending-only");
        var retry = args.Contains("--retry");
        if (name is not ("demo" or "collect" or "run" or "render") ||
            (pendingOnly || retry) && name != "run" ||
            args.Skip(1).Any(arg => arg is not ("--verbose" or "--pending-only" or "--retry")))
        {
            throw new InvalidDataException(Usage);
        }

        return new(name, args.Contains("--verbose"), pendingOnly, retry);
    }
}
