namespace ConfigRelease.Api.Http;

public sealed record RejectRequest(long ProposalId, string Reason) : IRequestBody
{
    public string? InvalidField()
    {
        if (!RequestRules.IsId(ProposalId))
        {
            return "proposalId";
        }
        return string.IsNullOrWhiteSpace(Reason) ? "reason" : null;
    }
}
