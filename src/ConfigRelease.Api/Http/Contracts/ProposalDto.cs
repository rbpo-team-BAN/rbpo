using System.Text.Json;

namespace ConfigRelease.Api.Http;

/// <summary>Предложение в ответах O2. Все поля присутствуют, незаполненные - null.</summary>
public sealed record ProposalDto(
    long Id, long AuthorId, int BaseVersion, JsonElement Changes, string Status,
    DateTime CreatedAt, DateTime? DecidedAt, long? DecidedBy, int? AppliedVersion,
    string? ReasonCode, string? ReasonText);
