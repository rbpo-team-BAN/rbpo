using System.Text.Json;

namespace ConfigRelease.Api.Http;

/// <summary>Текущая публикация с номером и схемой (O10 с includeSchema).</summary>
public sealed record PublicationDto(int Number, JsonElement Schema, JsonElement Values);
