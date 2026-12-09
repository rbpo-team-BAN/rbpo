namespace ConfigRelease.Api.Storage;

/// <summary>Виды событий истории в ответах API.</summary>
public static class EventTypes
{
    public const string kProposalSubmitted = "proposal_submitted";
    public const string kProposalApplied = "proposal_applied";
    public const string kProposalRejected = "proposal_rejected";
    public const string kProposalWithdrawn = "proposal_withdrawn";
    public const string kProposalConflict = "proposal_conflict";
    public const string kProposalSchemaInvalid = "proposal_schema_invalid";
    public const string kApproverAdded = "approver_added";
    public const string kApproverRemoved = "approver_removed";

    public static readonly string[] All =
    [
        kProposalSubmitted, kProposalApplied, kProposalRejected, kProposalWithdrawn,
        kProposalConflict, kProposalSchemaInvalid, kApproverAdded, kApproverRemoved,
    ];
}
