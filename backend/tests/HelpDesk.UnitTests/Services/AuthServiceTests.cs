using System.Text.Json;
using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Auth;
using HelpDesk.Api.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HelpDesk.UnitTests.Services;

public class AuthServiceTests
{
    private const string Password = "Test_Pass_1!";
    private const string Email = "ravi@helpdesk.local";

    private static async Task<(IAuthService Auth, UserManager<ApplicationUser> Users)> CreateAsync()
    {
        var databaseName = Guid.NewGuid().ToString();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(databaseName));
        services.AddSingleton<ISettingsService, SettingsService>();
        services.AddHelpDeskIdentity();
        services.Configure<JwtOptions>(options => options.SigningKey = new string('k', 40));
        services.AddSingleton<IJwtTokenService, JwtTokenService>();
        services.AddScoped<IAuthService, AuthService>();

        var scope = services.BuildServiceProvider().CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureCreatedAsync();
        await scope.ServiceProvider.GetRequiredService<ISettingsService>().LoadAsync();

        return (
            scope.ServiceProvider.GetRequiredService<IAuthService>(),
            scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>());
    }

    private static async Task CreateUserAsync(UserManager<ApplicationUser> users, bool active = true)
    {
        var user = new ApplicationUser
        {
            UserName = Email,
            Email = Email,
            FullName = "Ravi Requester",
            IsActive = active,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        Assert.True((await users.CreateAsync(user, Password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, Roles.Requester)).Succeeded);
    }

    private static Task<LoginResponse> LoginAsync(IAuthService auth, string email, string password) =>
        auth.LoginAsync(new LoginRequest(email, password), CancellationToken.None);

    [Fact]
    public async Task Valid_credentials_return_a_token_and_the_user_without_any_password_data()
    {
        var (auth, users) = await CreateAsync();
        await CreateUserAsync(users);

        var response = await LoginAsync(auth, Email, Password);

        Assert.False(string.IsNullOrWhiteSpace(response.AccessToken));
        Assert.Equal("Requester", response.User.Role);
        Assert.DoesNotContain("assword", JsonSerializer.Serialize(response));
    }

    [Theory]
    [InlineData("ravi@helpdesk.local", "Wrong_Pass_1!")]
    [InlineData("nobody@helpdesk.local", "Test_Pass_1!")]
    public async Task Wrong_credentials_give_the_same_generic_401_message(string email, string password)
    {
        var (auth, users) = await CreateAsync();
        await CreateUserAsync(users);

        var exception = await Assert.ThrowsAsync<UnauthorizedException>(() => LoginAsync(auth, email, password));

        Assert.Equal("Invalid email or password.", exception.Message);
    }

    [Fact]
    public async Task Inactive_account_gets_the_same_generic_401_message()
    {
        var (auth, users) = await CreateAsync();
        await CreateUserAsync(users, active: false);

        var exception = await Assert.ThrowsAsync<UnauthorizedException>(() => LoginAsync(auth, Email, Password));

        Assert.Equal("Invalid email or password.", exception.Message);
    }

    [Fact]
    public async Task Fifth_failed_login_locks_the_account_and_the_correct_password_is_then_refused()
    {
        var (auth, users) = await CreateAsync();
        await CreateUserAsync(users);

        for (var attempt = 1; attempt <= 4; attempt++)
        {
            await Assert.ThrowsAsync<UnauthorizedException>(() => LoginAsync(auth, Email, "Wrong_Pass_1!"));
        }

        var locked = await Assert.ThrowsAsync<ForbiddenException>(() => LoginAsync(auth, Email, "Wrong_Pass_1!"));
        Assert.Contains("locked", locked.Message);
        await Assert.ThrowsAsync<ForbiddenException>(() => LoginAsync(auth, Email, Password));
    }

    [Fact]
    public async Task A_successful_login_resets_the_failed_login_counter()
    {
        var (auth, users) = await CreateAsync();
        await CreateUserAsync(users);

        for (var attempt = 1; attempt <= 3; attempt++)
        {
            await Assert.ThrowsAsync<UnauthorizedException>(() => LoginAsync(auth, Email, "Wrong_Pass_1!"));
        }

        await LoginAsync(auth, Email, Password);

        for (var attempt = 1; attempt <= 4; attempt++)
        {
            await Assert.ThrowsAsync<UnauthorizedException>(() => LoginAsync(auth, Email, "Wrong_Pass_1!"));
        }
    }
}
