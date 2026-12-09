namespace ConfigRelease.Api.Storage;

/// <summary>current_publications: одна строка на пару, указывает текущую версию.</summary>
public sealed class CurrentPublication
{
    public long EnvId { get; init; }
    public int VersionNumber { get; set; }
}
