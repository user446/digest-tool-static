using DigestTool.Core;
using DigestTool.Core.Filtering;
using DigestTool.Core.Networking;

namespace DigestTool.Storage;

public sealed class ConfigurationFiles(string directory)
{
    public ModelFiles Models { get; } = new(directory);

    private sealed record SourceFile(
        List<WebInput> Websites,
        Dictionary<SourceKind, SourceSettings> Sources);

    private sealed record Prompts(
        string[] Editor,
        string[] Selection,
        string[] Summaries,
        string[] Evidence,
        string[] Response);

    public DigestSettings ReadSources()
    {
        var file = Read<SourceFile>("Sources.json");
        var terms = Read<List<string>>("SearchTerms.json");
        var rules = Read<List<IgnoreRule>>("IgnoreRules.json");

        if (file.Websites.Any(input => input == null || !PublicWebAddress.TryParse(input.Url, out _)) ||
            file.Sources.Values.Any(source => source == null || source.SearchPages is < 1 or > 3))
        {
            throw new InvalidDataException("Check public website addresses and searchPages (1–3) in Sources.json.");
        }

        if (terms.Count == 0 || terms.Any(string.IsNullOrWhiteSpace))
        {
            throw new InvalidDataException("SearchTerms.json needs non-empty search phrases.");
        }

        if (rules.Any(rule => rule == null || !ContentFilter.TryValidate(rule)))
        {
            throw new InvalidDataException("Invalid exclusion in IgnoreRules.json.");
        }

        return new(file.Websites.Distinct().ToList(), file.Sources, terms, rules);
    }

    public (EditorSettings Settings, string Prompt) ReadEditor()
    {
        var settings = Models.ReadSettings();
        var prompts = Read<Prompts>("Prompts.json");
        var sections = new[] { prompts.Editor, prompts.Selection, prompts.Summaries, prompts.Evidence, prompts.Response };
        if (sections.Any(section => section.Length == 0 || section.Any(string.IsNullOrWhiteSpace)))
        {
            throw new InvalidDataException("Each section in Prompts.json needs at least one instruction and no blank lines.");
        }

        return (settings, string.Join("\n\n", sections.Select(section => string.Join("\n", section))));
    }

    private T Read<T>(string file)
    {
        return JsonFiles.Read<T>(Path.Combine(directory, file));
    }
}
