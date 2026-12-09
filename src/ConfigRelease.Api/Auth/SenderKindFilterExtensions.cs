namespace ConfigRelease.Api.Auth;

/// <summary>Подключение <see cref="SenderKindFilter"/> к ручке.</summary>
public static class SenderKindFilterExtensions
{
    public static TBuilder ForUsers<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder
    {
        return builder.AddEndpointFilter(new SenderKindFilter(SenderKind.User));
    }

    public static TBuilder ForServiceClients<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder
    {
        return builder.AddEndpointFilter(new SenderKindFilter(SenderKind.ServiceClient));
    }
}
