namespace ConfigRelease.Api.Storage;

/// <summary>Коды завершения предложения в ответах API.</summary>
public static class ReasonCodes
{
    public const string kManualRejection = "manual_rejection";
    public const string kWithdrawn = "withdrawn";
    public const string kFieldConflict = "field_conflict";
    public const string kSchemaInvalid = "schema_invalid";

    public static readonly string[] All = [kManualRejection, kWithdrawn, kFieldConflict, kSchemaInvalid];
}
