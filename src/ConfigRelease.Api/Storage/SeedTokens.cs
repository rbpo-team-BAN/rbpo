namespace ConfigRelease.Api.Storage;

/// <summary>Выданные учебные токены. Возвращаются один раз и в базе не хранятся (D-01).</summary>
public sealed record SeedTokens(
    IReadOnlyDictionary<string, string> Users,
    IReadOnlyDictionary<string, string> ServiceClients);
