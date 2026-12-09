using ConfigRelease.Api.Http;

namespace ConfigRelease.Api.Auth;

/// <summary>
/// O1–O9 и O11 разрешены только людям, O10 - только сервисным клиентам (D-04, SR-08 п. 2–3).
/// Неверный вид отправителя - 403 до чтения тела запроса.
/// </summary>
public sealed class SenderKindFilter(SenderKind required) : IEndpointFilter
{
    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        if (context.HttpContext.GetSender().Kind != required)
        {
            return ValueTask.FromResult<object?>(ApiErrors.Forbidden());
        }

        return next(context);
    }
}
