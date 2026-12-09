using System.Text.Json.Serialization;
using ConfigRelease.Api.Storage;

namespace ConfigRelease.Api.Http;

/// <summary>
/// Тело запроса текущей конфигурации (O10). Без includeSchema или с false ответ - объект значений,
/// с true - номер, схема и значения (<see cref="PublicationDto"/>).
/// </summary>
public sealed record ConsumerRequest(string ConfigId, string Environment, bool IncludeSchema = false) : IRequestBody
{
    /// <summary>Окружение после проверки InvalidField. В JSON не входит.</summary>
    [JsonIgnore]
    public Env Env => RequestRules.ToEnv(Environment);

    public string? InvalidField()
    {
        if (!RequestRules.IsConfigId(ConfigId))
        {
            return "configId";
        }

        return RequestRules.IsEnvironment(Environment) ? null : "environment";
    }
}
