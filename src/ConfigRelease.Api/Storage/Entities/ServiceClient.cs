namespace ConfigRelease.Api.Storage;

/// <summary>service_clients: приложение-потребитель.</summary>
public sealed class ServiceClient
{
    public long Id { get; init; }
    public required string Name { get; init; }
}
