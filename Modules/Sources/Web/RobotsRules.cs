using System.Globalization;
using System.Text.RegularExpressions;

namespace DigestTool.Sources.Web;

internal sealed class RobotsRules(IReadOnlyList<RobotsRules.Rule> rules, TimeSpan crawlDelay = default)
{
    public static RobotsRules Allow { get; } = new([]);
    public TimeSpan CrawlDelay { get; } = crawlDelay;

    public static RobotsRules Parse(string text)
    {
        var groups = new List<Group>();
        var current = new Group();
        foreach (var line in text.Split('\n'))
        {
            var content = line.Split('#', 2)[0].Trim();
            var separator = content.IndexOf(':');
            if (separator < 0)
            {
                continue;
            }

            var field = content[..separator].Trim().ToLowerInvariant();
            var value = content[(separator + 1)..].Trim();
            if (field == "user-agent")
            {
                if (current.Rules.Count > 0 || current.CrawlDelay > TimeSpan.Zero)
                {
                    groups.Add(current);
                    current = new();
                }

                current.Agents.Add(value);
            }
            else if (field is "allow" or "disallow" && current.Agents.Count > 0 && value.Length > 0)
            {
                current.Rules.Add(CreateRule(field == "allow", value));
            }
            else if (field == "crawl-delay" && current.Agents.Count > 0 &&
                double.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var seconds) &&
                seconds > 0 && double.IsFinite(seconds))
            {
                current.CrawlDelay = TimeSpan.FromSeconds(Math.Min(seconds, int.MaxValue));
            }
        }

        groups.Add(current);
        var specific = groups.Where(group => group.Agents.Any(agent =>
            string.Equals(agent, "ButcherHeroDigest", StringComparison.OrdinalIgnoreCase))).ToList();
        var matching = specific.Count > 0 ? specific : groups.Where(group => group.Agents.Contains("*")).ToList();
        return new(matching.SelectMany(group => group.Rules).OrderByDescending(rule => rule.Weight)
            .ThenByDescending(rule => rule.Allowed).ToList(),
            matching.Select(group => group.CrawlDelay).DefaultIfEmpty().Max());
    }

    public bool Allows(string path)
    {
        try
        {
            return rules.FirstOrDefault(rule => rule.Pattern.IsMatch(path))?.Allowed ?? true;
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private static Rule CreateRule(bool allowed, string value)
    {
        var end = value.EndsWith('$');
        var pattern = string.Join(".*", value.TrimEnd('$').Split('*').Select(Regex.Escape));
        return new(new Regex("^" + pattern + (end ? "$" : ""), RegexOptions.CultureInvariant,
            TimeSpan.FromMilliseconds(30)), value.Count(character => character is not ('*' or '$')), allowed);
    }

    internal sealed record Rule(Regex Pattern, int Weight, bool Allowed);
    private sealed class Group
    {
        public List<string> Agents { get; } = [];
        public List<Rule> Rules { get; } = [];
        public TimeSpan CrawlDelay { get; set; }
    }
}
