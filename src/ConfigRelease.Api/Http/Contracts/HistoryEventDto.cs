using System.Text.Json;

namespace ConfigRelease.Api.Http;

/// <summary>Событие истории (O3, O9). environment - null для изменений списка апруверов.</summary>
public sealed record HistoryEventDto(
    long Id, string ConfigId, string? Environment, long ActorId, DateTime CreatedAt, string Type, JsonElement Details);
