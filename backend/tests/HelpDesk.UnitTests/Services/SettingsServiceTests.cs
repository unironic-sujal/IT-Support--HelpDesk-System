using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HelpDesk.UnitTests.Services;

public class SettingsServiceTests
{
    private static async Task<SettingsService> CreateAsync(bool load)
    {
        var databaseName = Guid.NewGuid().ToString();
        var provider = new ServiceCollection()
            .AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(databaseName))
            .BuildServiceProvider();

        using (var scope = provider.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureCreatedAsync();
        }

        var sut = new SettingsService(provider.GetRequiredService<IServiceScopeFactory>());
        if (load)
        {
            await sut.LoadAsync();
        }

        return sut;
    }

    [Fact]
    public async Task Reading_before_loading_throws()
    {
        var sut = await CreateAsync(load: false);

        Assert.Throws<InvalidOperationException>(() => sut.GetInt(SettingKeys.AuthLockoutMinutes));
    }

    [Fact]
    public async Task Loaded_settings_match_the_seeded_values()
    {
        var sut = await CreateAsync(load: true);

        Assert.Equal(5, sut.GetInt(SettingKeys.AuthMaxFailedAccessAttempts));
        Assert.Equal(15, sut.GetInt(SettingKeys.AuthLockoutMinutes));
        Assert.Equal(60, sut.GetInt(SettingKeys.AuthJwtExpiryMinutes));
        Assert.Equal(10, sut.GetInt(SettingKeys.AuthLoginRateLimitPerMinute));
    }

    [Fact]
    public async Task The_ai_switches_are_seeded_on()
    {
        var sut = await CreateAsync(load: true);

        Assert.True(sut.GetBool(SettingKeys.AiIntakeEnabled));
        Assert.True(sut.GetBool(SettingKeys.AiAssigneeSuggestionEnabled));
        Assert.True(sut.GetBool(SettingKeys.AiWorkbenchEnabled));
    }

    [Fact]
    public async Task A_setting_that_is_not_a_boolean_cannot_be_read_as_one()
    {
        var sut = await CreateAsync(load: true);

        Assert.Throws<FormatException>(() => sut.GetBool(SettingKeys.CalendarWorkingDays));
    }

    [Fact]
    public async Task Sla_targets_map_each_priority()
    {
        var sut = await CreateAsync(load: true);

        Assert.Equal(240, sut.GetSlaTargetMinutes(Priority.Critical));
        Assert.Equal(480, sut.GetSlaTargetMinutes(Priority.High));
        Assert.Equal(1440, sut.GetSlaTargetMinutes(Priority.Medium));
        Assert.Equal(4320, sut.GetSlaTargetMinutes(Priority.Low));
    }

    [Fact]
    public async Task Unknown_key_throws()
    {
        var sut = await CreateAsync(load: true);

        Assert.Throws<InvalidOperationException>(() => sut.GetInt("Does.Not.Exist"));
    }
}
