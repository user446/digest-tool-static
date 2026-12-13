namespace DigestTool.Storage;

public sealed class ApiKeys(string directory, Func<string, string?> environment)
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    public string FilePath { get; } = Path.Combine(directory, "keys.json");

    public static ApiKeys ForCurrentUser()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify);
        if (!Path.IsPathFullyQualified(home))
        {
            throw new InvalidDataException("Cannot locate the current user's local application data folder.");
        }

        return new(Path.Combine(home, "ButcherHeroDigestStatic"), Environment.GetEnvironmentVariable);
    }

    public string? Get(string name)
    {
        var value = environment(name);
        if (string.IsNullOrWhiteSpace(value))
        {
            value = Read().GetValueOrDefault(name);
        }

        return value == null ? null : Validate(name, value);
    }

    public bool FromEnvironment(string name)
    {
        return !string.IsNullOrWhiteSpace(environment(name));
    }

    public IReadOnlyCollection<string> StoredNames()
    {
        return Read().Keys;
    }

    public void Set(string name, string value)
    {
        var key = Validate(name, value);
        EnsureDirectory();
        using var exclusive = LockUpdates();
        var entries = Read();
        entries[name] = key;
        JsonFiles.Write(FilePath, entries, privateFile: true);
    }

    public bool Remove(string name)
    {
        if (!File.Exists(FilePath))
        {
            return false;
        }

        RequirePrivate(directory);
        using var exclusive = LockUpdates();
        var entries = Read();
        if (!entries.Remove(name))
        {
            return false;
        }

        JsonFiles.Write(FilePath, entries, privateFile: true);
        return true;
    }

    private FileStream LockUpdates()
    {
        return File.Open(Path.Combine(directory, "keys.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
    }

    private Dictionary<string, string> Read()
    {
        if (!File.Exists(FilePath))
        {
            return [];
        }

        RequirePrivate(directory);
        RequirePrivate(FilePath);
        return JsonFiles.Read<Dictionary<string, string>>(FilePath);
    }

    private void EnsureDirectory()
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(directory);
        }
        else
        {
            Directory.CreateDirectory(directory, OwnerOnly);
        }

        RequirePrivate(directory);
    }

    private static void RequirePrivate(string path)
    {
        if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint) ||
            !OperatingSystem.IsWindows() && (File.GetUnixFileMode(path) & ~OwnerOnly) != 0)
        {
            throw new InvalidDataException($"Check {path}. Use a private file or directory with no links or group or public access.");
        }
    }

    private static string Validate(string name, string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length == 0 || trimmed.Any(character => character is < '!' or > '~'))
        {
            throw new InvalidDataException($"Check {name}. Enter a single non-empty token without spaces.");
        }

        return trimmed;
    }
}
