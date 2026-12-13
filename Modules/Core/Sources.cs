namespace DigestTool.Core;

public enum SourceState
{
    Checked,
    Partial,
    Disabled,
    SetupRequired,
    RateLimited,
    Unavailable
}

public sealed record SourceCheck(
    string Name,
    SourceState State,
    int Found,
    DateTimeOffset? LastSuccessfulAt = null,
    DateTimeOffset? RetryAt = null,
    string? Reason = null);

public sealed record SourceContext(
    DigestSettings Settings,
    DateTimeOffset Now,
    DateTimeOffset Since,
    IReadOnlyList<ContentItem> Tracked);

public sealed record SourceResult(
    SourceState State,
    IReadOnlyList<ContentItem> Items,
    IReadOnlyList<string>? RemovedIds = null,
    DateTimeOffset? RetryAt = null,
    string? Reason = null);

public interface IContentSource
{
    SourceKind Kind { get; }
    string Name => Kind.ToString();
    Task<SourceResult> CollectAsync(SourceContext context, CancellationToken cancellationToken);
}

public enum ConnectionState
{
    SetupRequired,
    Unavailable,
    Rejected,
    RateLimited,
    InvalidResponse
}

public sealed class IntegrationException(
    ConnectionState state,
    DateTimeOffset? retryAt = null,
    string? reason = null) : Exception(reason ?? state.ToString())
{
    public ConnectionState State { get; } = state;
    public DateTimeOffset? RetryAt { get; } = retryAt;

    public static IntegrationException Invalid(string reason)
    {
        return new(ConnectionState.InvalidResponse, reason: reason);
    }
}
