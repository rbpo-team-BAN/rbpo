using System.Text.Json.Serialization;
using ConfigRelease.Api.Storage;

namespace ConfigRelease.Api.Http;

/// <summary>Тело запроса с парой (O1–O3).</summary>
public sealed record PairRequest(string ConfigId, string Environment) : IRequestBody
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
