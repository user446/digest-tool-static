using DigestTool.Storage;

namespace DigestTool.CLI;

internal static class KeyCommands
{
    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["openrouter"] = "OPENROUTER_API_KEY",
        ["youtube"] = "YOUTUBE_API_KEY",
        ["reddit-client-id"] = "REDDIT_CLIENT_ID",
        ["reddit-refresh-token"] = "REDDIT_REFRESH_TOKEN",
        ["x"] = "X_BEARER_TOKEN"
    };

    public static string Resolve(string name)
    {
        return Names.GetValueOrDefault(name)
            ?? Names.Values.FirstOrDefault(value => value.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException("Unknown credential. Run keys list for supported names.");
    }

    public static async Task ExecuteAsync(Command command, ApiKeys keys, CancellationToken cancellationToken)
    {
        if (command.Key is not { } name)
        {
            List(keys);
            return;
        }

        if (command.Name == "remove")
        {
            Console.WriteLine(keys.Remove(name) ? $"[Keys] Removed {name}." : $"[Keys] No local value for {name}.");
        }
        else
        {
            var value = await SecretInput.ReadAsync(name, cancellationToken);
            keys.Set(name, value);
            Console.WriteLine($"[Keys] Saved {name} in {keys.FilePath}.");
        }

        if (keys.FromEnvironment(name))
        {
            Console.WriteLine($"[Keys] {name} is still supplied by the environment and takes priority.");
        }
    }

    public static void List(ApiKeys keys)
    {
        var saved = keys.StoredNames();
        Console.WriteLine($"[Keys] {keys.FilePath} · local plain text");
        foreach (var (alias, name) in Names)
        {
            var location = (keys.FromEnvironment(name), saved.Contains(name)) switch
            {
                (true, true) => "environment overrides saved value",
                (true, false) => "environment",
                (false, true) => "saved",
                _ => "missing"
            };
            Console.WriteLine($"[Keys] {alias,-21} {name,-22} {location}");
        }
    }
}
