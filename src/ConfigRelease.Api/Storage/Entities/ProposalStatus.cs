namespace ConfigRelease.Api.Storage;

/// <summary>Статус предложения: in_review, applied или rejected. В базе хранится строкой.</summary>
public enum ProposalStatus
{
    InReview,
    Applied,
    Rejected,
}
