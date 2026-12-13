using DigestTool.Intelligence;
using DigestTool.Storage;

namespace DigestTool.CLI;

internal static class ModelCommands
{
    public static int Execute(ModelFiles files, string? selection)
    {
        if (selection == null)
        {
            return List(files);
        }

        var name = selection.EndsWith(".curl", StringComparison.Ordinal) ? selection : selection + ".curl";
        var request = Read(files, name);
        files.Select(name);
        Console.WriteLine($"[Models] Selected {name} · {request.Model}");
        return 0;
    }

    public static OpenRouterRequest Read(ModelFiles files, string name)
    {
        var text = files.Read(name);
        try
        {
            return OpenRouterRequest.Parse(text);
        }
        catch (InvalidDataException error)
        {
            throw new InvalidDataException($"{name} · {error.Message}");
        }
    }

    private static int List(ModelFiles files)
    {
        var active = files.ReadSettings().Request;
        var found = false;
        var valid = true;
        foreach (var name in files.Names())
        {
            try
            {
                var request = Read(files, name);
                var marker = name == active ? "active" : "valid";
                Console.WriteLine($"[Models] {marker,-6} · {name} · {request.Model}");
                found |= name == active;
            }
            catch (InvalidDataException error)
            {
                valid = false;
                Console.Error.WriteLine($"[Models] Invalid · {error.Message}");
            }
        }

        if (!found)
        {
            Console.Error.WriteLine("[Models] No valid active template. Use models use <name> to select one.");
        }

        return valid && found ? 0 : 2;
    }
}
