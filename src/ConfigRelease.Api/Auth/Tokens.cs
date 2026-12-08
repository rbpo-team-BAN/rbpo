using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace ConfigRelease.Api.Auth;

/// <summary>Токен - 32 случайных байта в base64url. В базе хранится только его SHA-256.</summary>
public static class Tokens
{
    public static string Generate() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    public static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));
}
