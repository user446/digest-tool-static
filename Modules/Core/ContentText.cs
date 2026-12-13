using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace DigestTool.Core;

public static partial class ContentText
{
    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex Words();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    public static string? SourceTag(string? language)
    {
        if (string.IsNullOrWhiteSpace(language))
        {
            return null;
        }

        var subtags = language.Trim().Split('-');
        var first = subtags[0];
        if (first.Length is < 2 or > 3 || !first.All(char.IsAsciiLetter) ||
            first.Equals("und", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return first.ToLowerInvariant();
    }

    public static string Normalize(string value)
    {
        return string.Join(' ', Words().Matches(value.ToLowerInvariant()).Select(match => match.Value));
    }

    public static string Compact(string? value, int max = 6000)
    {
        var text = Whitespace().Replace(value ?? "", " ").Trim();
        if (text.Length <= max)
        {
            return text;
        }

        var end = char.IsHighSurrogate(text[max - 1]) ? max - 1 : max;
        return text[..end].TrimEnd();
    }

    public static string Redact(string text, int limit)
    {
        return ContentText.Compact(ContactOrCredential().Replace(text, "[redacted]"), limit);
    }

    [GeneratedRegex("""https?://\S+|\b[\w.+-]+@[\w.-]+\.[A-Za-z]{2,}\b|@[A-Za-z0-9_]{2,32}|\b(?:sk-[A-Za-z0-9_-]{12,}|AIza[A-Za-z0-9_-]{30,}|gh[pousr]_[A-Za-z0-9_]{20,})\b""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex ContactOrCredential();

    public static string Hash(string value)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }

    public static bool TryHttpUrl(string? url, out Uri uri)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var candidate) &&
            candidate.Scheme is "https" or "http" && candidate.UserInfo.Length == 0 &&
            candidate.Host.Length > 0)
        {
            uri = candidate;
            return true;
        }

        uri = null!;
        return false;
    }

    public static string UrlKey(string url)
    {
        if (!TryHttpUrl(url, out var uri))
        {
            return "";
        }

        var query = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(part => !part.StartsWith("utm_", StringComparison.OrdinalIgnoreCase))
            .Where(part => !part.StartsWith("fbclid=", StringComparison.OrdinalIgnoreCase))
            .Where(part => !part.StartsWith("gclid=", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal);
        var path = uri.AbsolutePath.TrimEnd('/');
        var parameters = string.Join('&', query);
        return uri.IdnHost.ToLowerInvariant().TrimStartWww() + path +
            (parameters.Length == 0 ? "" : "?" + parameters);
    }

    private static string TrimStartWww(this string host)
    {
        return host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host;
    }
}
