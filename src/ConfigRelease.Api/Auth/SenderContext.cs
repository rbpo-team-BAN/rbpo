namespace ConfigRelease.Api.Auth;

/// <summary>
/// Отправитель запроса хранится в HttpContext.Items. Его кладёт <see cref="BearerTokenHandler"/>
/// после успешного входа, ручки и фильтры берут его оттуда.
/// </summary>
public static class SenderContext
{
    private static readonly object ItemKey = new();

    public static void SetSender(this HttpContext context, Sender sender)
    {
        context.Items[ItemKey] = sender;
    }

    /// <summary>
    /// Отправитель текущего запроса. Есть у всех ручек, кроме открытого /health:
    /// без входа запрос отклоняется с 401 раньше, чем дойдёт до ручки.
    /// </summary>
    public static Sender GetSender(this HttpContext context)
    {
        if (context.Items.TryGetValue(ItemKey, out var value) && value is Sender sender)
        {
            return sender;
        }

        throw new InvalidOperationException("Отправитель не определён: ручка должна требовать вход.");
    }
}
