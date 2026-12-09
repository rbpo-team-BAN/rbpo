namespace ConfigRelease.Api.Storage;

/// <summary>Результат шага команды: что ответить клиенту и сохранять ли изменения.</summary>
public readonly record struct CommandOutcome(IResult Result, bool Commit)
{
    public static CommandOutcome Save(IResult result) => new(result, true);
    public static CommandOutcome Discard(IResult result) => new(result, false);
}
