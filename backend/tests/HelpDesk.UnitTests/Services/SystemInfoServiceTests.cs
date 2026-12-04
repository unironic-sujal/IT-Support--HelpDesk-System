using HelpDesk.Api.Data;
using HelpDesk.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;

namespace HelpDesk.UnitTests.Services;

public class SystemInfoServiceTests
{
    [Fact]
    public async Task GetInfoAsync_returns_build_number_environment_clock_time_and_seeded_sub_category_count()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var now = new DateTimeOffset(2026, 12, 1, 9, 30, 0, TimeSpan.Zero);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Build:Number"] = "42" })
            .Build();
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(e => e.EnvironmentName).Returns("Testing");
        var sut = new SystemInfoService(db, new FakeTimeProvider(now), environment.Object, configuration);

        var info = await sut.GetInfoAsync(CancellationToken.None);

        Assert.Equal("42", info.BuildNumber);
        Assert.Equal("Testing", info.Environment);
        Assert.Equal(now, info.UtcNow);
        Assert.Equal(9, info.SubCategoryCount);
    }
}
