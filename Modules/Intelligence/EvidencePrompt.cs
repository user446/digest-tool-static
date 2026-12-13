using System.Globalization;
using System.Text.Json;
using DigestTool.Core;

namespace DigestTool.Intelligence;

internal sealed class EvidencePrompt
{
    private readonly Dictionary<string, string> _ids = [];
    public string Body { get; }

    public EvidencePrompt(EditorialInput input)
    {
        var entries = input.Pending.Concat(input.Context).ToList();
        var aliases = new Dictionary<string, string>();
        foreach (var item in entries)
        {
            var alias = (aliases.Count + 1).ToString(CultureInfo.InvariantCulture);
            aliases.Add(item.Id, alias);
            _ids.Add(alias, item.Id);
        }

        var pending = input.Pending.Select(item => Describe(item, aliases));
        var context = input.Context.Select(item => Describe(item, aliases));
        Body = JsonSerializer.Serialize(new { pending, context }, DigestJson.Options);
    }

    public EditorialOutput Resolve(EditorialOutput output)
    {
        var cards = output.Cards.Select(ResolveCard).ToList();
        var skipped = output.SkippedIds.Select(ResolveId).ToList();
        return new(cards, skipped);
    }

    private CardDraft ResolveCard(CardDraft card)
    {
        if (card == null || card.Claims.Any(claim => claim == null))
        {
            throw IntegrationException.Invalid("Missing card or claim");
        }

        var claims = card.Claims.Select(claim => claim with
        {
            EvidenceIds = claim.EvidenceIds.Select(ResolveId).ToList()
        }).ToList();

        return card with
        {
            EvidenceIds = card.EvidenceIds.Select(ResolveId).ToList(),
            Claims = claims
        };
    }

    private string ResolveId(string alias)
    {
        if (alias == null || !_ids.TryGetValue(alias, out var id))
        {
            throw IntegrationException.Invalid("Unknown evidence ID");
        }

        return id;
    }

    private static object Describe(ContentItem item, Dictionary<string, string> aliases)
    {
        return new
        {
            id = aliases[item.Id],
            item.Source,
            item.Material,
            item.Basis,
            item.Language,
            thread = aliases.GetValueOrDefault($"{item.Source}:{item.ThreadId}"),
            title = ContentText.Redact(item.Title, 180),
            text = item.Basis == ContentBasis.TitleOnly ? null : ContentText.Redact(item.Text, 1200)
        };
    }
}
