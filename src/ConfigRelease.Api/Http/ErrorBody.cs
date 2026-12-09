using System.Text.Json.Serialization;

namespace ConfigRelease.Api.Http;

/// <summary>
/// Тело ответа об ошибке: код нарушения и, если применимо, поле или правило.
/// Текст исключений, стек и содержимое запроса в ответ не попадают (D-03).
/// </summary>
public sealed record ErrorBody(
    string Code,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Field = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Rule = null);
