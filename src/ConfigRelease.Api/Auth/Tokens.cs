using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace ConfigRelease.Api.Auth;

/// <summary>
/// Токен - 32 случайных байта из криптографического генератора в base64url, 43 символа (D-01).
/// В базе хранится только SHA-256 токена: соль и медленный хеш не нужны, перебирать нечего.
/// </summary>
public static class Tokens
{
    public static string Generate() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    public static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));
}
