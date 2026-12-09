namespace ConfigRelease.Api.Storage;

/// <summary>users: человек. is_admin даёт право управлять списками апруверов prod.</summary>
public sealed class User
{
    public long Id { get; init; }
    public required string Login { get; init; }
    public bool IsAdmin { get; init; }
}
