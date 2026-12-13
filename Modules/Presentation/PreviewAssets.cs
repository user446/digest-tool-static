namespace DigestTool.Presentation;

internal static class PreviewAssets
{
    public static readonly Lazy<string> Styles = new(Load);

    private static string Load()
    {
        var css = ReadText("Preview.css");
        foreach (var family in new[] { "russoone", "manrope" })
        {
            foreach (var subset in new[] { "cyrillic", "latin" })
            {
                var name = $"{family}-{subset}";
                css = css.Replace("@" + name, Encode($"Fonts.{name}.woff2"));
            }

            css += "\n/*\n" + ReadText($"Fonts.{family}-OFL.txt") + "\n*/\n";
        }

        return css;
    }

    private static Stream Open(string name)
    {
        return typeof(PreviewAssets).Assembly.GetManifestResourceStream("DigestTool.Presentation." + name)
            ?? throw new InvalidDataException($"Missing presentation resource {name}.");
    }

    private static string ReadText(string name)
    {
        using var reader = new StreamReader(Open(name));
        return reader.ReadToEnd();
    }

    private static string Encode(string name)
    {
        using var stream = Open(name);
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return Convert.ToBase64String(bytes.ToArray());
    }
}
