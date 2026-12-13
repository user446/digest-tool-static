using System.Text.Json;
using DigestTool.Core;

namespace DigestTool.Storage;

public static class JsonFiles
{
    public static T Read<T>(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            return JsonSerializer.Deserialize<T>(file, DigestJson.Options)
                ?? throw new InvalidDataException($"Empty data in {Path.GetFileName(path)}");
        }
        catch (JsonException exception)
        {
            var location = exception.LineNumber is { } line ? $" near line {line + 1}" : "";
            throw new InvalidDataException($"Invalid JSON in {Path.GetFileName(path)}{location}.");
        }
    }

    public static void Write<T>(string path, T value, bool privateFile = false)
    {
        WriteText(path, JsonSerializer.Serialize(value, DigestJson.Options) + Environment.NewLine, privateFile);
    }

    public static void WriteText(string path, string value, bool privateFile = false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (privateFile && !OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        try
        {
            using (var writer = new StreamWriter(temporary, options))
            {
                writer.Write(value);
            }

            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
