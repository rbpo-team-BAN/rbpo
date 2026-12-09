namespace ConfigRelease.Api.Storage;

/// <summary>proposals: предложение изменений. Содержимое после отправки не меняется.</summary>
public sealed class Proposal
{
    public long Id { get; init; }
    public long EnvId { get; init; }
    public long AuthorId { get; init; }
    public int BaseVersion { get; init; }
    public required string ChangesJson { get; init; }
    public ProposalStatus Status { get; set; }
    public DateTime CreatedAt { get; init; }
    public DateTime? DecidedAt { get; set; }
    public long? DecidedBy { get; set; }
    public string? ReasonCode { get; set; }
    public string? ReasonText { get; set; }
    public int? AppliedVersion { get; set; }
}
