namespace ConfigRelease.Api.Storage;

/// <summary>prod_approvers: апрувер prod конфигурации. Список меняет администратор (O8).</summary>
public sealed class ProdApprover
{
    public required string ConfigId { get; init; }
    public long UserId { get; init; }
}
