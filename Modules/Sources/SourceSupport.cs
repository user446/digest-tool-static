using System.Net.Http.Headers;
using DigestTool.Core;

namespace DigestTool.Sources;

internal static class SourceSupport
{
    public const string UserAgent = "ButcherHeroDigest/1.0";

    public static string Required(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new IntegrationException(ConnectionState.SetupRequired, reason: "Missing credentials");
        }

        return value.Trim();
    }

    public static HttpRequestMessage Bearer(string url, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    public static string[] SearchTerms(DigestSettings settings)
    {
        return settings.SearchTerms.Select(term => ContentText.Compact(term, 90).Replace("\"", ""))
            .Where(term => term.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(8).ToArray();
    }

    public static string QuotedOrQuery(DigestSettings settings, int maximumLength)
    {
        const string separator = " OR ";
        var terms = new List<string>();
        var length = 0;
        foreach (var term in SearchTerms(settings))
        {
            var quoted = $"\"{term}\"";
            var extra = quoted.Length + (terms.Count == 0 ? 0 : separator.Length);
            if (length + extra > maximumLength)
            {
                break;
            }

            terms.Add(quoted);
            length += extra;
        }

        return string.Join(separator, terms);
    }

    public static int DailySelection(DateTimeOffset now, int count)
    {
        return DateOnly.FromDateTime(now.UtcDateTime).DayNumber % count;
    }
}
