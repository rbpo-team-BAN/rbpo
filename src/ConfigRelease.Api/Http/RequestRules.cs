using ConfigRelease.Api.Storage;

namespace ConfigRelease.Api.Http;

/// <summary>Общие правила значений в телах запросов (контракт API в D-04).</summary>
public static class RequestRules
{
    /// <summary>Наибольший ID, который JavaScript читает точно: 2^53 - 1.</summary>
    public const long kMaxId = 9_007_199_254_740_991;

    public static bool IsConfigId(string value)
    {
        return value.Length > 0;
    }

    /// <summary>Окружение - только "dev" или "prod", без других регистров.</summary>
    public static bool IsEnvironment(string value)
    {
        return value is "dev" or "prod";
    }

    public static Env ToEnv(string environment)
    {
        return environment == "prod" ? Env.Prod : Env.Dev;
    }

    public static bool IsId(long value)
    {
        return value is > 0 and <= kMaxId;
    }

    public static bool IsVersionNumber(int value)
    {
        return value > 0;
    }
}
