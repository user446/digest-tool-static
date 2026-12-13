using DigestTool.Core.Networking;

namespace DigestTool.Core;

public static class CardValidation
{
    public static IReadOnlyList<DigestCard> Validate(
        EditorialInput input,
        EditorialOutput response,
        string? model)
    {
        var available = input.Pending.Concat(input.Context).ToDictionary(item => item.Id);
        var pending = input.Pending.Select(item => item.Id).ToHashSet();
        var assigned = new HashSet<string>();
        var cards = new List<DigestCard>();
        foreach (var draft in response.Cards)
        {
            if (draft == null || draft.EvidenceIds.Count == 0 ||
                !draft.EvidenceIds.Any(pending.Contains) ||
                draft.EvidenceIds.Any(id => id == null || !available.ContainsKey(id)))
            {
                throw IntegrationException.Invalid("Unknown or missing evidence");
            }

            foreach (var id in draft.EvidenceIds.Where(pending.Contains))
            {
                Assign(id, assigned);
            }

            var evidence = draft.EvidenceIds.Select(id => available[id].ToEvidence()).ToList();
            cards.Add(CreateCard(draft, evidence, model));
        }

        foreach (var id in response.SkippedIds)
        {
            Assign(id, assigned);
        }

        if (!assigned.SetEquals(pending))
        {
            throw IntegrationException.Invalid("Wrong or missing publication IDs");
        }

        return cards;
    }

    private static void Assign(string id, HashSet<string> assigned)
    {
        if (!assigned.Add(id))
        {
            throw IntegrationException.Invalid("Publication assigned more than once");
        }
    }

    private static DigestCard CreateCard(CardDraft draft, List<Evidence> evidence, string? model)
    {
        if (ContentText.Normalize(draft.Topic).Length == 0 || string.IsNullOrWhiteSpace(draft.Title) ||
            string.IsNullOrWhiteSpace(draft.Summary) || draft.Claims.Count > 4 ||
            evidence.Any(link => !PublicWebAddress.TrySourceLink(link.Url, out _)))
        {
            throw IntegrationException.Invalid("Invalid card fields");
        }

        var claims = draft.Claims.Select(claim => ValidateClaim(claim, evidence)).ToList();
        var topic = ContentText.Compact(draft.Topic, 100);
        if (evidence.All(link => link.Basis == ContentBasis.TitleOnly))
        {
            return new(topic, evidence[0].Title, "Доступен только заголовок.", evidence, [], model);
        }

        if (!draft.Summary.Any(character => character is >= 'А' and <= 'я' or 'ё' or 'Ё'))
        {
            throw IntegrationException.Invalid("Russian summary missing");
        }

        return new(topic, ContentText.Compact(draft.Title, 180), ContentText.Compact(draft.Summary, 1200),
            evidence, claims, model);
    }

    private static DigestClaim ValidateClaim(DigestClaim claim, List<Evidence> evidence)
    {
        if (claim == null || string.IsNullOrWhiteSpace(claim.Text) || claim.EvidenceIds.Count == 0 ||
            claim.EvidenceIds.Any(id => !evidence.Any(link => link.Id == id)))
        {
            throw IntegrationException.Invalid("Invalid claim reference");
        }

        var links = evidence.Where(link => claim.EvidenceIds.Contains(link.Id));
        var discussion = links.All(link => link.Material is MaterialKind.Discussion or MaterialKind.Reply);
        var kind = discussion && claim.Kind == ClaimKind.Attributed ? ClaimKind.Opinion : claim.Kind;
        return claim with { Kind = kind, Text = ContentText.Compact(claim.Text, 550) };
    }
}
