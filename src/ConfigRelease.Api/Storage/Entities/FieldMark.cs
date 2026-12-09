namespace ConfigRelease.Api.Storage;

/// <summary>field_marks: номер последней публикации, в которой менялось поле.</summary>
public sealed class FieldMark
{
    public long EnvId { get; init; }
    public required string FieldName { get; init; }
    public int LastChangedVersion { get; set; }
}
