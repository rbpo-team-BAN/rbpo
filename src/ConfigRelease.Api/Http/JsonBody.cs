using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;

namespace ConfigRelease.Api.Http;

/// <summary>
/// Чтение JSON-тела команды по шагам 1–2 D-03. Используется всеми ручками с телом.
/// 1. Только Content-Type application/json (иначе 415); не больше 16 384 байт - по заголовку
///    и по фактически прочитанным байтам, чтение прекращается на 16 385-м байте (иначе 413).
/// 2. Корректный UTF-8; один JSON-объект без комментариев, завершающих запятых и данных после него;
///    без повтора имени в одном объекте; не глубже 8 уровней, корень - первый (иначе 400).
/// 3. Только после этого тело привязывается к записи запроса TRequest: обязательные поля есть,
///    типы точные (строка "5" не число, 5.0 не целое), затем TRequest.InvalidField() проверяет значения.
/// Лишние поля тела игнорируются: модель запроса состоит только из своих полей (D-04).
/// Исключение - запросы с [JsonUnmappedMemberHandling(Disallow)]: в них лишнее поле в корне даёт 400
/// unknown_field с именем поля. Так RFC 0001 требует для отправки предложения (O4).
/// </summary>
public static class JsonBody
{
    public const int kMaxBytes = 16_384;
    public const int kMaxDepth = 8;

    private static readonly JsonSerializerOptions BindOptions = new(JsonSerializerDefaults.Web)
    {
        NumberHandling = JsonNumberHandling.Strict,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    private static readonly ConcurrentDictionary<Type, string[]> RequiredFields = new();

    private static readonly ConcurrentDictionary<Type, string[]?> AllowedFields = new();

    /// <summary>Читает, проверяет и привязывает тело. Возвращает либо запрос, либо готовый ответ об ошибке.</summary>
    public static async Task<(TRequest? Request, IResult? Error)> ReadAsync<TRequest>(HttpRequest request, CancellationToken ct)
        where TRequest : class, IRequestBody
    {
        if (!IsJsonContentType(request.ContentType))
        {
            return (default, ApiErrors.UnsupportedMediaType());
        }

        if (request.ContentLength > kMaxBytes)
        {
            return (default, ApiErrors.PayloadTooLarge());
        }

        var buffer = new byte[kMaxBytes + 1];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = await request.Body.ReadAsync(buffer.AsMemory(length), ct);
            if (read == 0)
            {
                break;
            }

            length += read;
        }
        if (length > kMaxBytes)
        {
            return (default, ApiErrors.PayloadTooLarge());
        }

        var bytes = buffer.AsMemory(0, length);
        var structureError = CheckStructure(bytes.Span);
        if (structureError is not null)
        {
            return (default, structureError);
        }

        return Bind<TRequest>(bytes);
    }

    /// <summary>Шаг 3: привязка проверенного тела к записи запроса.</summary>
    private static (TRequest? Request, IResult? Error) Bind<TRequest>(ReadOnlyMemory<byte> bytes)
        where TRequest : class, IRequestBody
    {
        using (var document = JsonDocument.Parse(bytes))
        {
            // Лишнее поле называем по имени. Сериализатор отклонил бы его без имени поля.
            var allowed = AllowedFieldsOf(typeof(TRequest));
            if (allowed is not null)
            {
                foreach (var property in document.RootElement.EnumerateObject())
                {
                    if (!allowed.Contains(property.Name, StringComparer.Ordinal))
                    {
                        return (default, ApiErrors.BadRequest("unknown_field", property.Name));
                    }
                }
            }

            // Отсутствующее обязательное поле называем по имени: сериализатор сообщил бы только тип.
            foreach (var field in RequiredFieldsOf(typeof(TRequest)))
            {
                if (!document.RootElement.TryGetProperty(field, out _))
                {
                    return (default, ApiErrors.BadRequest("invalid_body", field));
                }
            }
        }

        TRequest? value;
        try
        {
            value = JsonSerializer.Deserialize<TRequest>(bytes.Span, BindOptions);
        }
        catch (JsonException e)
        {
            // Path вида "$.configId" указывает поле с неверным типом или null.
            var field = e.Path is { Length: > 2 } path && path.StartsWith("$.", StringComparison.Ordinal) ? path.Substring(2) : null;
            return (default, ApiErrors.BadRequest("invalid_body", field));
        }

        if (value is null)
        {
            return (default, ApiErrors.BadRequest("invalid_body"));
        }

        var invalid = value.InvalidField();
        return invalid is null ? (value, null) : (default, ApiErrors.BadRequest("invalid_body", invalid));
    }

    /// <summary>Поля основного конструктора записи без значения по умолчанию, в camelCase.</summary>
    private static string[] RequiredFieldsOf(Type type)
    {
        return RequiredFields.GetOrAdd(type, t => t.GetConstructors()
            .OrderByDescending(c => c.GetParameters().Length)
            .First()
            .GetParameters()
            .Where(p => !p.HasDefaultValue)
            .Select(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name!))
            .ToArray());
    }

    /// <summary>
    /// Все поля основного конструктора в camelCase, если тип запрещает лишние поля.
    /// Для остальных типов null: лишние поля игнорируются.
    /// </summary>
    private static string[]? AllowedFieldsOf(Type type)
    {
        return AllowedFields.GetOrAdd(type, t =>
        {
            var handling = t.GetCustomAttribute<JsonUnmappedMemberHandlingAttribute>()?.UnmappedMemberHandling;
            if (handling != JsonUnmappedMemberHandling.Disallow)
            {
                return null;
            }

            return t.GetConstructors()
                .OrderByDescending(c => c.GetParameters().Length)
                .First()
                .GetParameters()
                .Select(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name ?? ""))
                .ToArray();
        });
    }

    private static bool IsJsonContentType(string? contentType)
    {
        if (!MediaTypeHeaderValue.TryParse(contentType, out var parsed))
        {
            return false;
        }

        if (!string.Equals(parsed.MediaType, "application/json", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return parsed.CharSet is null || string.Equals(parsed.CharSet.Trim('"'), "utf-8", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Проверка структуры потоковым Utf8JsonReader до построения документа.</summary>
    private static IResult? CheckStructure(ReadOnlySpan<byte> bytes)
    {
        if (!Utf8.IsValid(bytes))
        {
            return ApiErrors.BadRequest("invalid_encoding");
        }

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
            {
                return ApiErrors.BadRequest("invalid_json");
            }

            if (reader.TokenType != JsonTokenType.StartObject)
            {
                return ApiErrors.BadRequest("invalid_body");
            }

            do
            {
                switch (reader.TokenType)
                {
                    case JsonTokenType.StartObject:
                    case JsonTokenType.StartArray:
                        if (scopes.Count + 1 > kMaxDepth)
                        {
                            return ApiErrors.BadRequest("too_deep");
                        }

                        scopes.Push(reader.TokenType == JsonTokenType.StartObject
                            ? new HashSet<string>(StringComparer.Ordinal)
                            : null);
                        break;
                    case JsonTokenType.EndObject:
                    case JsonTokenType.EndArray:
                        scopes.Pop();
                        break;
                    case JsonTokenType.PropertyName:
                        // Имена сравниваются после декодирования JSON-строк: "\u0061" и "a" - одно имя.
                        var name = reader.GetString()!;
                        if (!scopes.Peek()!.Add(name))
                        {
                            return ApiErrors.BadRequest("duplicate_key", name);
                        }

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
}
