namespace ConfigRelease.Api.Http;

/// <summary>Тело изменения списка апруверов prod (O8).</summary>
public sealed record ApproverChangeRequest(string ConfigId, long UserId) : IRequestBody
{
    public string? InvalidField()
    {
        if (!RequestRules.IsConfigId(ConfigId))
        {
            return "configId";
        }

        return RequestRules.IsId(UserId) ? null : "userId";
    }
}
