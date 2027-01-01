using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Infrastructure.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace HelpDesk.UnitTests.Data;

/// <summary>Seed:Mode "Once": the first users of a real deployment.</summary>
public class FirstUsersTests
{
    private const string AdminPassword = "First_Pass_1!";

    private static Dictionary<string, string?> Settings() => new()
    {
        ["Seed:Mode"] = "Once",
        ["Seed:AdminPassword"] = AdminPassword,
        ["Seed:Emails:Asha"] = "asha@example.com",
        ["Seed:Emails:Meera"] = "meera@example.com",
        ["Seed:Emails:Ravi"] = "team+ravi@example.com",
        ["Seed:Emails:Priya"] = "team+priya@example.com",
        ["Seed:Emails:Sam"] = "sam@example.com",
        ["Seed:Emails:Neha"] = "neha@example.com",
        ["Seed:Emails:Omar"] = "omar@example.com",
    };

    private static async Task<(DbSeeder Seeder, UserManager<ApplicationUser> Users, AppDbContext Db)> CreateAsync(Dictionary<string, string?> settings)
    {
        var databaseName = Guid.NewGuid().ToString();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(databaseName));
        services.AddHelpDeskIdentity();

        var scope = services.BuildServiceProvider().CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return (new DbSeeder(users, db, TimeProvider.System, configuration, NullLogger<DbSeeder>.Instance), users, db);
    }

    [Fact]
    public async Task The_first_start_creates_the_seven_people_with_their_real_addresses_roles_managers_and_work()
    {
        var (seeder, users, db) = await CreateAsync(Settings());

        await seeder.SeedAsync();

        Assert.Equal(7, await db.Users.CountAsync());
        Assert.DoesNotContain(await db.Users.ToListAsync(), user => user.Email!.EndsWith("@helpdesk.local", StringComparison.Ordinal));
        var ravi = (await users.FindByEmailAsync("team+ravi@example.com"))!;
        var meera = (await users.FindByEmailAsync("meera@example.com"))!;
        var neha = (await users.FindByEmailAsync("neha@example.com"))!;
        Assert.Equal(meera.Id, ravi.ReportingManagerId);
        Assert.True(await users.IsInRoleAsync(neha, Roles.Assignee));
        Assert.Equal(5, await db.AssigneeSubCategories.CountAsync(link => link.AssigneeId == neha.Id));
    }

    [Fact]
    public async Task Only_the_Admin_has_a_password_and_everyone_has_to_choose_their_own()
    {
        var (seeder, users, db) = await CreateAsync(Settings());

        await seeder.SeedAsync();

        var asha = (await users.FindByEmailAsync("asha@example.com"))!;
        Assert.True(await users.CheckPasswordAsync(asha, AdminPassword));
        var everyone = await db.Users.ToListAsync();
        Assert.All(everyone, user => Assert.True(user.MustChangePassword));
        Assert.All(everyone.Where(user => user.Id != asha.Id), user => Assert.Null(user.PasswordHash));
    }

    [Fact]
    public async Task A_later_start_undoes_nothing_an_Admin_changed()
    {
        var (seeder, users, db) = await CreateAsync(Settings());
        await seeder.SeedAsync();
        var ravi = (await users.FindByEmailAsync("team+ravi@example.com"))!;
        ravi.ReportingManagerId = null;
        db.AssigneeSubCategories.RemoveRange(db.AssigneeSubCategories);
        await db.SaveChangesAsync();
        await users.DeleteAsync((await users.FindByEmailAsync("team+priya@example.com"))!);

        await seeder.SeedAsync();

        Assert.Equal(6, await db.Users.CountAsync());
        Assert.Empty(db.AssigneeSubCategories);
        Assert.Null((await users.FindByEmailAsync("team+ravi@example.com"))!.ReportingManagerId);
    }

    [Fact]
    public async Task Missing_wrong_and_repeated_addresses_are_all_named_and_nobody_is_created()
    {
        var settings = Settings();
        settings["Seed:Emails:Ravi"] = null;
        settings["Seed:Emails:Sam"] = "not an address";
        settings["Seed:Emails:Omar"] = "NEHA@example.com";
        var (seeder, _, db) = await CreateAsync(settings);

        var problem = await Assert.ThrowsAsync<InvalidOperationException>(() => seeder.SeedAsync());

        Assert.Contains("Seed:Emails:Ravi", problem.Message);
        Assert.Contains("Seed:Emails:Sam", problem.Message);
        Assert.Contains("Seed:Emails:Omar", problem.Message);
        Assert.DoesNotContain("Seed:Emails:Neha", problem.Message);
        Assert.Empty(db.Users);
    }
}
