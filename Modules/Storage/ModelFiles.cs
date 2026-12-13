using DigestTool.Core;

namespace DigestTool.Storage;

public sealed class ModelFiles(string directory)
{
    private readonly string _settings = Path.Combine(directory, "OpenRouter.json");
    private readonly string _folder = Path.Combine(directory, "Models");

    public EditorSettings ReadSettings()
    {
        var settings = JsonFiles.Read<EditorSettings>(_settings);
        if (settings.BatchSize is < 1 or > 8)
        {
            throw new InvalidDataException("OpenRouter.json requires a batchSize of 1–8.");
        }

        return settings;
    }

    public IEnumerable<string> Names()
    {
        if (!Directory.Exists(_folder))
        {
            throw new InvalidDataException("Missing Configuration/Models folder.");
        }

        return new DirectoryInfo(_folder).EnumerateFiles("*.curl")
            .Select(file => file.Name)
            .Order(StringComparer.Ordinal);
    }

    public string Read(string name)
    {
        if (name.Length <= 5 || !name.EndsWith(".curl", StringComparison.Ordinal) ||
            !char.IsAsciiLetterOrDigit(name[0]) ||
            !name.All(character => char.IsAsciiLetterOrDigit(character) || "-_.".Contains(character)))
        {
            throw new InvalidDataException("Use a .curl file name from Configuration/Models without a directory.");
        }

        var file = new FileInfo(Path.Combine(_folder, name));
        if (!file.Exists || file.LinkTarget != null || file.Length > 65_536)
        {
            throw new InvalidDataException("Choose a local .curl file up to 64 KiB. Run models list to see the choices.");
        }

        return File.ReadAllText(file.FullName);
    }

    public void Select(string name)
    {
        var settings = ReadSettings();
        JsonFiles.Write(_settings, settings with { Request = name });
    }
}
