namespace ConfigRelease.Api.Schema;

/// <summary>Правило схемы: значение поля Left не больше значения поля Right.</summary>
public sealed record LessOrEqualRule(string Left, string Right)
{
    /// <summary>Имя правила в ответах об ошибке, например lessOrEqual:minPoolSize:maxPoolSize.</summary>
    public string Name => $"lessOrEqual:{Left}:{Right}";
}
