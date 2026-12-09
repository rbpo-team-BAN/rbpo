namespace ConfigRelease.Api.Http;

public static class ApiErrors
{
    public static IResult Error(int status, string code, string? field = null, string? rule = null) =>
        Results.Json(new ErrorBody(code, field, rule), ApiJson.Options, statusCode: status);

    public static IResult Unauthorized() => Error(StatusCodes.Status401Unauthorized, "unauthorized");

    /// <summary>Нет прав, неверный вид отправителя или несуществующая конфигурация - одинаковый ответ.</summary>
    public static IResult Forbidden() => Error(StatusCodes.Status403Forbidden, "forbidden");

    public static IResult NotFound() => Error(StatusCodes.Status404NotFound, "not_found");

    public static IResult BadRequest(string code, string? field = null) =>
        Error(StatusCodes.Status400BadRequest, code, field);

    public static IResult PayloadTooLarge() => Error(StatusCodes.Status413PayloadTooLarge, "payload_too_large");

    public static IResult UnsupportedMediaType() =>
        Error(StatusCodes.Status415UnsupportedMediaType, "unsupported_media_type");

    public static IResult DatabaseBusy() => Error(StatusCodes.Status503ServiceUnavailable, "database_busy");

    public static IResult Internal() => Error(StatusCodes.Status500InternalServerError, "internal_error");
}
