using System.Net;

namespace ConfigRelease.Tests;

public class HealthTests
{
    [Fact]
    public async Task Health_without_token_returns_200()
    {
        using var factory = new ConfigReleaseFactory();
        var response = await factory.CreateClient().GetAsync("/health", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
