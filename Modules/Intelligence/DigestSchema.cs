namespace DigestTool.Intelligence;

internal static class DigestSchema
{
    private static readonly object Text = new { type = "string" };
    private static readonly object Strings = new { type = "array", items = Text };

    public static object Strict { get; } = Root();

    private static object Claim() => new
    {
        type = "object",
        additionalProperties = false,
        properties = new
        {
            kind = new { type = "string", @enum = new[] { "attributed", "opinion", "bugReport", "disputed" } },
            text = Text,
            evidenceIds = Strings
        },
        required = new[] { "kind", "text", "evidenceIds" }
    };

    private static object Card() => new
    {
        type = "object",
        additionalProperties = false,
        properties = new
        {
            topic = Text,
            title = Text,
            summary = Text,
            evidenceIds = Strings,
            claims = new { type = "array", items = Claim(), maxItems = 4 }
        },
        required = new[] { "topic", "title", "summary", "evidenceIds", "claims" }
    };

    private static object Root() => new
    {
        type = "object",
        additionalProperties = false,
        properties = new
        {
            cards = new { type = "array", items = Card() },
            skippedIds = Strings
        },
        required = new[] { "cards", "skippedIds" }
    };
}
