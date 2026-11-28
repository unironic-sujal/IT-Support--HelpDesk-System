using HelpDesk.Api.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;

namespace HelpDesk.UnitTests.Services;

public class SystemInfoServiceTests
{
    [Fact]
    public async Task GetInfoAsync_returns_build_number_environment_and_clock_time()
    {
        var now = new DateTimeOffset(2026, 12, 1, 9, 30, 0, TimeSpan.Zero);
        var clock = new FakeTimeProvider(now);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Build:Number"] = "42" })
            .Build();
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(e => e.EnvironmentName).Returns("Testing");
        var sut = new SystemInfoService(clock, environment.Object, configuration);

        var info = await sut.GetInfoAsync(CancellationToken.None);

        Assert.Equal("42", info.BuildNumber);
        Assert.Equal("Testing", info.Environment);
        Assert.Equal(now, info.UtcNow);
    }
}
