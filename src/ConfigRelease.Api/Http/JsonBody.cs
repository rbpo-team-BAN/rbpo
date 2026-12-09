using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Unicode;

namespace ConfigRelease.Api.Http;

/// <summary>
/// Чтение JSON-тела команды по шагам 1–2 D-03. Используется всеми ручками с телом.
/// 1. Только Content-Type application/json (иначе 415); не больше 16 384 байт - по заголовку
///    и по фактически прочитанным байтам, чтение прекращается на 16 385-м байте (иначе 413).
/// 2. Корректный UTF-8; один JSON-объект без комментариев, завершающих запятых и данных после него;
///    без повтора имени в одном объекте; не глубже 8 уровней, корень - первый (иначе 400).
/// Только после этого строится JsonDocument и читаются поля.
/// </summary>
public sealed class JsonBody
{
    public const int MaxBytes = 16_384;
    public const int MaxDepth = 8;

    /// <summary>Наибольший ID, который JavaScript читает точно: 2^53 - 1 (RFC 0001, раздел 3).</summary>
    public const long MaxId = 9_007_199_254_740_991;

    private readonly JsonElement root;

    private JsonBody(JsonElement root) => this.root = root;

    /// <summary>Читает и проверяет тело. Возвращает либо тело, либо готовый ответ об ошибке.</summary>
    public static async Task<(JsonBody? Body, IResult? Error)> ReadAsync(HttpRequest request, CancellationToken ct)
    {
        if (!IsJsonContentType(request.ContentType))
            return (null, ApiErrors.UnsupportedMediaType());
        if (request.ContentLength > MaxBytes)
            return (null, ApiErrors.PayloadTooLarge());

        var buffer = new byte[MaxBytes + 1];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = await request.Body.ReadAsync(buffer.AsMemory(length), ct);
            if (read == 0)
                break;
            length += read;
        }
        if (length > MaxBytes)
            return (null, ApiErrors.PayloadTooLarge());

        var bytes = buffer.AsMemory(0, length);
        var structureError = CheckStructure(bytes.Span);
        if (structureError is not null)
            return (null, structureError);

        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 64 });
        return (new JsonBody(document.RootElement.Clone()), null);
    }

    private static bool IsJsonContentType(string? contentType)
    {
        if (!MediaTypeHeaderValue.TryParse(contentType, out var parsed))
            return false;
        if (!string.Equals(parsed.MediaType, "application/json", StringComparison.OrdinalIgnoreCase))
            return false;
        return parsed.CharSet is null || string.Equals(parsed.CharSet.Trim('"'), "utf-8", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Проверка структуры потоковым Utf8JsonReader до построения документа.</summary>
    private static IResult? CheckStructure(ReadOnlySpan<byte> bytes)
    {
        if (!Utf8.IsValid(bytes))
            return ApiErrors.BadRequest("invalid_encoding");

        // Комментарии и завершающие запятые запрещены настройками по умолчанию.
        // Данные после корневого значения reader отклоняет сам (isFinalBlock: true).
        var reader = new Utf8JsonReader(bytes, isFinalBlock: true, new JsonReaderState(new JsonReaderOptions
        {
            CommentHandling = JsonCommentHandling.Disallow,
            AllowTrailingCommas = false,
            MaxDepth = 64, // глубину считаем сами, чтобы ответить своим кодом
        }));

        // Для каждого открытого объекта - набор уже прочитанных имён; для массива - null.
        var scopes = new Stack<HashSet<string>?>();
        try
        {
            if (!reader.Read())
                return ApiErrors.BadRequest("invalid_json");
            if (reader.TokenType != JsonTokenType.StartObject)
                return ApiErrors.BadRequest("invalid_body");

            do
            {
                switch (reader.TokenType)
                {
                    case JsonTokenType.StartObject:
                    case JsonTokenType.StartArray:
                        if (scopes.Count + 1 > MaxDepth)
                            return ApiErrors.BadRequest("too_deep");
                        scopes.Push(reader.TokenType == JsonTokenType.StartObject
                            ? new HashSet<string>(StringComparer.Ordinal)
                            : null);
                        break;
                    case JsonTokenType.EndObject:
                    case JsonTokenType.EndArray:
                        scopes.Pop();
                        break;
                    case JsonTokenType.PropertyName:
                        // Имена сравниваются после декодирования JSON-строк: "a" и "a" - одно имя.
                        var name = reader.GetString()!;
                        if (!scopes.Peek()!.Add(name))
                            return ApiErrors.BadRequest("duplicate_key", name);
                        break;
                }
            } while (reader.Read());
        }
        catch (JsonException)
        {
            return ApiErrors.BadRequest("invalid_json");
        }
        catch (InvalidOperationException)
        {
            return ApiErrors.BadRequest("invalid_json");
        }

        return null;
    }

    public JsonElement Root => root;

    /// <summary>Обязательная непустая строка.</summary>
    public bool TryGetString(string name, out string value, out IResult? error)
    {
        value = "";
        error = null;
        if (root.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.String &&
            element.GetString() is { Length: > 0 } text)
        {
            value = text;
            return true;
        }
        error = ApiErrors.BadRequest("invalid_body", name);
        return false;
    }

    /// <summary>Обязательное поле environment: "dev" или "prod".</summary>
    public bool TryGetEnvironment(out Storage.Env env, out IResult? error)
    {
        env = Storage.Env.Dev;
        error = null;
        if (root.TryGetProperty("environment", out var element) && element.ValueKind == JsonValueKind.String)
        {
            switch (element.GetString())
            {
                case "dev":
                    env = Storage.Env.Dev;
                    return true;
                case "prod":
                    env = Storage.Env.Prod;
                    return true;
            }
        }
        error = ApiErrors.BadRequest("invalid_body", "environment");
        return false;
    }

    /// <summary>Обязательный положительный целый ID не больше 2^53 - 1. Строка "5" и 5.0 не принимаются.</summary>
    public bool TryGetId(string name, out long value, out IResult? error)
    {
        value = 0;
        error = null;
        if (root.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.Number &&
            IsPlainInteger(element) && element.TryGetInt64(out var number) && number is > 0 and <= MaxId)
        {
            value = number;
            return true;
        }
        error = ApiErrors.BadRequest("invalid_body", name);
        return false;
    }

    /// <summary>Обязательный положительный номер версии (int32).</summary>
    public bool TryGetVersionNumber(string name, out int value, out IResult? error)
    {
        value = 0;
        error = null;
        if (root.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.Number &&
            IsPlainInteger(element) && element.TryGetInt32(out var number) && number > 0)
        {
            value = number;
            return true;
        }
        error = ApiErrors.BadRequest("invalid_body", name);
        return false;
    }

    /// <summary>Необязательное логическое поле: отсутствует - false.</summary>
    public bool TryGetOptionalBool(string name, out bool value, out IResult? error)
    {
        value = false;
        error = null;
        if (!root.TryGetProperty(name, out var element))
            return true;
        if (element.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            value = element.GetBoolean();
            return true;
        }
        error = ApiErrors.BadRequest("invalid_body", name);
        return false;
    }

    // 5.0 и 5e0 - числа, но не записи целого ID.
    private static bool IsPlainInteger(JsonElement element)
    {
        var raw = element.GetRawText();
        return raw.AsSpan().IndexOfAny('.', 'e', 'E') < 0;
    }
}

/// <summary>Пара «конфигурация + окружение» из тела запроса (Pair в RFC 0001).</summary>
public readonly record struct PairKey(string ConfigId, Storage.Env Env)
{
    public static bool TryRead(JsonBody body, out PairKey pair, out IResult? error)
    {
        pair = default;
        if (!body.TryGetString("configId", out var configId, out error) ||
            !body.TryGetEnvironment(out var env, out error))
            return false;
        pair = new PairKey(configId, env);
        return true;
    }
}
