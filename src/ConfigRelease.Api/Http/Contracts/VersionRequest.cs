using System.Text.Json.Serialization;
using ConfigRelease.Api.Storage;

namespace ConfigRelease.Api.Http;

/// <summary>Тело запроса версии по номеру (O1, /versions/get).</summary>
public sealed record VersionRequest(string ConfigId, string Environment, int Number) : IRequestBody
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

        if (!RequestRules.IsEnvironment(Environment))
        {
            return "environment";
        }

        return RequestRules.IsVersionNumber(Number) ? null : "number";
    }
}
