namespace ConfigRelease.Api.Storage;

/// <summary>config_envs: пара «конфигурация + окружение».</summary>
public sealed class ConfigEnv
{
    public long Id { get; init; }
    public required string ConfigId { get; init; }
    public Env Env { get; init; }
}
