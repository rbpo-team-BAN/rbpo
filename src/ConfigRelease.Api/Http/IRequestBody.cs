namespace ConfigRelease.Api.Http;

/// <summary>Тело запроса, которое после привязки проверяет свои значения.</summary>
public interface IRequestBody
{
    /// <summary>Имя первого поля с недопустимым значением или null, если всё допустимо.</summary>
    string? InvalidField();
}
