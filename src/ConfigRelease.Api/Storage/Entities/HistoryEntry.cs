namespace ConfigRelease.Api.Storage;

/// <summary>history: запись о действии. Через API не меняется и не удаляется.</summary>
public sealed class HistoryEntry
{
    public long Id { get; init; }
    public required string ConfigId { get; init; }
    public long? EnvId { get; init; }
    public long? ProposalId { get; init; }
    public long ActorId { get; init; }
    public DateTime CreatedAt { get; init; }
    public required string EventType { get; init; }
    public required string DetailsJson { get; init; }
}
