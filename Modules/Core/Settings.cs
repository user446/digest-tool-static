namespace DigestTool.Core;

public enum IgnoreField
{
    Domain,
    Account,
    UrlPrefix,
    Regex
}

public enum WebInputKind
{
    Feed,
    Index,
    Article
}

public sealed record IgnoreRule(IgnoreField Field, string Pattern, SourceKind? Source = null);
public sealed record WebInput(WebInputKind Kind, string Url);
public sealed record SourceSettings(
    bool Enabled = false,
    string Communities = "",
    int SearchPages = 1);

public sealed record DigestSettings(
    IReadOnlyList<WebInput> Websites,
    IReadOnlyDictionary<SourceKind, SourceSettings> Sources,
    IReadOnlyList<string> SearchTerms,
    IReadOnlyList<IgnoreRule> IgnoreRules);

public sealed record EditorSettings(string Request, int BatchSize);
