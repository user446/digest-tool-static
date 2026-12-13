using System.Text.Json.Serialization;

namespace DigestTool.Core;

public enum SourceKind
{
    Reddit,
    X,
    YouTube,
    Web
}

public enum MaterialKind
{
    News,
    Article,
    Review,
    Guide,
    Video,
    Discussion,
    Reply
}

public enum ContentBasis
{
    TitleOnly,
    Description,
    Excerpt,
    FullText
}

public enum ClaimKind
{
    Attributed,
    Opinion,
    BugReport,
    Disputed
}

public enum RunMode
{
    Demo,
    Live
}

public sealed record ContentItem(
    SourceKind Source,
    string ExternalId,
    MaterialKind Material,
    string Url,
    string Title,
    string Text,
    ContentBasis Basis,
    string Author,
    string? AuthorId,
    DateTimeOffset? PublishedAt,
    DateTimeOffset CollectedAt,
    string? ThreadId = null,
    string? ThreadUrl = null,
    string? OriginalUrl = null,
    bool IsRepost = false,
    DateTimeOffset? ExpiresAt = null,
    string? Language = null,
    DateTimeOffset? UpdatedAt = null)
{
    [JsonIgnore]
    public string Id => $"{Source}:{ExternalId}";

    [JsonIgnore]
    public string Fingerprint => ContentText.Hash(ContentText.Normalize(
        string.IsNullOrWhiteSpace(Text) ? Title : Text));

    public Evidence ToEvidence()
    {
        return new(
            Id, Source, Url, ThreadUrl, Title, Author, PublishedAt, CollectedAt, Basis, Material, ExpiresAt, UpdatedAt);
    }
}

public sealed record Evidence(
    string Id,
    SourceKind Source,
    string Url,
    string? ThreadUrl,
    string Title,
    string Author,
    DateTimeOffset? PublishedAt,
    DateTimeOffset CollectedAt,
    ContentBasis Basis,
    MaterialKind Material,
    DateTimeOffset? ExpiresAt = null,
    DateTimeOffset? UpdatedAt = null);

public sealed record DigestClaim(ClaimKind Kind, string Text, IReadOnlyList<string> EvidenceIds);
