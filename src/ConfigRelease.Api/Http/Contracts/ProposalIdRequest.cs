namespace ConfigRelease.Api.Http;

/// <summary>Тело запроса предложения по ID (O2, /proposals/get).</summary>
public sealed record ProposalIdRequest(long ProposalId) : IRequestBody
{
    public string? InvalidField()
    {
        return RequestRules.IsId(ProposalId) ? null : "proposalId";
    }
}
