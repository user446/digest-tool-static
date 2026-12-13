using System.Text.RegularExpressions;
using DigestTool.Core.Networking;

namespace DigestTool.Core.Filtering;

public sealed class ContentFilter(DigestSettings settings)
{
    private static readonly string[] GameNames =
    [
        "butcher hero",
        "butcherhero",
        "butcherheroofficial",
        "hook n chew",
        "hooknchew",
        "hook and chew",
        "hook chew",
        "бутчер хиро",
        "бутчер херо"
    ];
    private readonly IReadOnlyList<Regex?> _patterns = settings.IgnoreRules.Select(Compile).ToList();

    public bool IsRelevant(ContentItem item, bool relevantThread = false)
    {
        if (relevantThread && item.Material == MaterialKind.Reply)
        {
            return true;
        }

        var words = ContentText.Normalize($"{item.Title} {item.Text} {item.Url}");
        var evidence = $" {words} ";
        if (GameNames.Any(name => evidence.Contains($" {name} ", StringComparison.Ordinal)))
        {
            return true;
        }

        return settings.SearchTerms.Select(ContentText.Normalize)
            .Any(term => term.Length > 0 && evidence.Contains($" {term} ", StringComparison.Ordinal)) ||
            evidence.Contains(" monster idle rpg ") && evidence.Contains(" multicast ");
    }

    public bool IsOfficial(ContentItem item)
    {
        return settings.IgnoreRules.Select((rule, index) => (rule, regex: _patterns[index]))
            .Any(match => Matches(match.rule, match.regex, item));
    }

    public bool IsAllowed(ContentItem item)
    {
        if (item.IsRepost || IsOfficial(item) || string.IsNullOrWhiteSpace(item.Title))
        {
            return false;
        }

        var link = item.Basis == ContentBasis.TitleOnly ? item.OriginalUrl : item.Text.Trim();
        if (link != null && !link.Any(char.IsWhiteSpace) && ContentText.TryHttpUrl(link, out var target) &&
            IsOfficial(item with { Url = target.AbsoluteUri }))
        {
            return false;
        }

        return PublicWebAddress.TrySourceLink(item.Url, out _);
    }

    public static bool TryValidate(IgnoreRule rule)
    {
        if (string.IsNullOrWhiteSpace(rule.Pattern) || rule.Pattern.Length > 512)
        {
            return false;
        }

        return rule.Field switch
        {
            IgnoreField.Regex => Compile(rule) is not null,
            IgnoreField.Domain => Uri.CheckHostName(rule.Pattern.Trim()) == UriHostNameType.Dns,
            IgnoreField.UrlPrefix => ContentText.TryHttpUrl(rule.Pattern, out _),
            _ => true
        };
    }

    private static bool Matches(IgnoreRule rule, Regex? regex, ContentItem item)
    {
        if (rule.Source is { } source && source != item.Source)
        {
            return false;
        }

        var pattern = rule.Pattern.Trim();
        if (pattern.Length == 0)
        {
            return false;
        }

        return rule.Field switch
        {
            IgnoreField.Domain => MatchDomain(item.Url, pattern),
            IgnoreField.Account => SameAccount(item.Author, pattern) || SameAccount(item.AuthorId, pattern),
            IgnoreField.UrlPrefix => MatchUrlPrefix(item.Url, pattern),
            IgnoreField.Regex => MatchesRegex(regex, $"{item.Url}\n{item.Author}\n{item.AuthorId}"),
            _ => false
        };
    }

    private static bool MatchUrlPrefix(string url, string prefix)
    {
        var target = ContentText.UrlKey(url);
        var rule = ContentText.UrlKey(prefix);
        return rule.Length > 0 && (target.Equals(rule, StringComparison.OrdinalIgnoreCase) ||
            target.StartsWith(rule + "/", StringComparison.OrdinalIgnoreCase) ||
            target.StartsWith(rule + "?", StringComparison.OrdinalIgnoreCase));
    }

    private static bool MatchDomain(string url, string pattern)
    {
        return ContentText.TryHttpUrl(url, out var uri) &&
            (string.Equals(uri.IdnHost, pattern, StringComparison.OrdinalIgnoreCase) ||
            uri.IdnHost.EndsWith("." + pattern, StringComparison.OrdinalIgnoreCase));
    }

    private static bool SameAccount(string? first, string second)
    {
        return first is not null && string.Equals(AccountKey(first), AccountKey(second), StringComparison.OrdinalIgnoreCase);
    }

    private static string AccountKey(string value)
    {
        var account = value.Trim().TrimStart('@');
        return account.StartsWith("u/", StringComparison.OrdinalIgnoreCase) ? account[2..] : account;
    }

    private static Regex? Compile(IgnoreRule rule)
    {
        if (rule.Field != IgnoreField.Regex || rule.Pattern.Length > 512)
        {
            return null;
        }

        try
        {
            return new Regex(rule.Pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
                TimeSpan.FromMilliseconds(50));
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static bool MatchesRegex(Regex? regex, string input)
    {
        try
        {
            return regex?.IsMatch(input) == true;
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }
}
