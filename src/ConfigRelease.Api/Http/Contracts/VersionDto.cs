namespace ConfigRelease.Api.Http;

/// <summary>Версия пары в списке O1.</summary>
public sealed record VersionDto(int Number, DateTime PublishedAt, long? PublishedBy, bool IsCurrent);
