using System.Text;

namespace DigestTool.CLI;

internal static class SecretInput
{
    public static async Task<string> ReadAsync(string name, CancellationToken cancellationToken)
    {
        if (Console.IsInputRedirected)
        {
            return await Console.In.ReadLineAsync(cancellationToken) ?? "";
        }

        Console.Error.WriteLine("This command saves plain text in your user profile. Press Esc to cancel.");
        Console.Error.Write($"Enter {name} (hidden) > ");
        var previous = Console.TreatControlCAsInput;
        try
        {
            Console.TreatControlCAsInput = true;
            return ReadHidden(cancellationToken);
        }
        finally
        {
            Console.TreatControlCAsInput = previous;
            Console.Error.WriteLine();
        }
    }

    private static string ReadHidden(CancellationToken cancellationToken)
    {
        var input = new StringBuilder();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Escape || key.KeyChar == '\u0003')
            {
                throw new OperationCanceledException();
            }

            if (key.Key == ConsoleKey.Enter)
            {
                return input.ToString();
            }

            if (key.Key == ConsoleKey.Backspace && input.Length > 0)
            {
                input.Length--;
            }
            else if (!char.IsControl(key.KeyChar))
            {
                input.Append(key.KeyChar);
            }
        }
    }
}
