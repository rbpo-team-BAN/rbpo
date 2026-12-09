using System.Text.Json;

namespace ConfigRelease.Api.Http;

/// <summary>Версия пары со схемой и значениями (O1, /versions/get).</summary>
public sealed record VersionDetailDto(
    int Number, DateTime PublishedAt, long? PublishedBy, bool IsCurrent, JsonElement Schema, JsonElement Values);
