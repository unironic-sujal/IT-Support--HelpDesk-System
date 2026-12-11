using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Services;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace HelpDesk.UnitTests.Services;

public class CatalogServiceTests
{
    private static async Task<CatalogService> CreateAsync()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var settings = new Mock<ISettingsService>();
        settings
            .Setup(s => s.GetSlaTargetMinutes(It.IsAny<Priority>()))
            .Returns((Priority priority) => priority switch
            {
                Priority.Critical => 240,
                Priority.High => 480,
                Priority.Medium => 1440,
                _ => 4320,
            });

        return new CatalogService(db, settings.Object);
    }

    [Fact]
    public async Task Returns_the_nine_active_sub_categories_in_display_order()
    {
        var sut = await CreateAsync();

        var items = await sut.GetSubCategoriesAsync(CancellationToken.None);

        Assert.Equal(9, items.Count);
        Assert.Equal("Hardware", items[0].Name);
    }

    [Fact]
    public async Task Each_sub_category_carries_the_sla_target_of_its_default_priority()
    {
        var sut = await CreateAsync();

        var items = await sut.GetSubCategoriesAsync(CancellationToken.None);

        Assert.Equal(1440, items.Single(item => item.Name == "Hardware").SlaTargetMinutes);
        Assert.Equal(480, items.Single(item => item.Name == "Server / Network Outage").SlaTargetMinutes);
        Assert.Equal(4320, items.Single(item => item.Name == "Printer & Peripherals").SlaTargetMinutes);
    }

    [Fact]
    public async Task The_outage_sub_category_cannot_go_below_High()
    {
        var sut = await CreateAsync();

        var outage = (await sut.GetSubCategoriesAsync(CancellationToken.None)).Single(item => item.Name == "Server / Network Outage");

        Assert.Equal(Priority.High, outage.DefaultPriority);
        Assert.Equal(Priority.High, outage.MinimumPriority);
    }
}
