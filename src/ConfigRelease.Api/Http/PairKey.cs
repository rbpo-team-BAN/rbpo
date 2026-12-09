namespace ConfigRelease.Api.Http;

/// <summary>Пара «конфигурация + окружение» из тела запроса (Pair в D-04).</summary>
public readonly record struct PairKey(string ConfigId, Storage.Env Env)
{
    public static bool TryRead(JsonBody body, out PairKey pair, out IResult? error)
    {
        pair = default;
        if (!body.TryGetString("configId", out var configId, out error) ||
            !body.TryGetEnvironment(out var env, out error))
        {
            return false;
        }

        pair = new PairKey(configId, env);
        return true;
    }
}
