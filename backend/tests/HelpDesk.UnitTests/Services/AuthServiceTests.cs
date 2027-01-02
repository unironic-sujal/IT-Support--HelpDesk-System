using System.Text.Json;
using FluentValidation;
using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Auth;
using HelpDesk.Api.Infrastructure.Email;
using HelpDesk.Api.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.JsonWebTokens;
using Xunit;

namespace HelpDesk.UnitTests.Services;

public class AuthServiceTests
{
    private const string Password = "Test_Pass_1!";
    private const string Email = "ravi@helpdesk.local";
    private static readonly SignInClient Client = new("203.0.113.7", "Chrome on Windows");

    private sealed record Rig(IAuthService Auth, UserManager<ApplicationUser> Users, AppDbContext Db, RecordingOutbox Outbox, NoWaitClock Clock);

    /// <summary>The real date with a stopwatch that stands still. A wait is written down and ends at once, so the tests do not sit it out.</summary>
    private sealed class NoWaitClock : TimeProvider
    {
        public List<TimeSpan> Waits { get; } = [];

        public override long GetTimestamp() => 0;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Waits.Add(dueTime);
            return base.CreateTimer(callback, state, TimeSpan.Zero, period);
        }
    }

    private static async Task<(IAuthService Auth, UserManager<ApplicationUser> Users)> CreateAsync()
    {
        var rig = await CreateRigAsync();
        return (rig.Auth, rig.Users);
    }

    private static async Task<Rig> CreateRigAsync(RemovedByAnotherCall? interceptor = null)
    {
        var databaseName = Guid.NewGuid().ToString();
        var services = new ServiceCollection();
        services.AddLogging();
        var clock = new NoWaitClock();
        services.AddSingleton<TimeProvider>(clock);
        services.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(databaseName).AddInterceptors(interceptor ?? new RemovedByAnotherCall()));
        services.AddSingleton<ISettingsService, SettingsService>();
        services.AddHelpDeskIdentity();
        services.Configure<JwtOptions>(options => options.SigningKey = new string('k', 40));
        services.AddSingleton<IJwtTokenService, JwtTokenService>();
        services.Configure<NotificationOptions>(options => options.PublicBaseUrl = "https://helpdesk.test/");
        var outbox = new RecordingOutbox();
        services.AddSingleton<IEmailOutbox>(outbox);
        services.AddSingleton<ISignInRecorder, SignInRecorder>();
        services.AddScoped<IAuthService, AuthService>();

        var scope = services.BuildServiceProvider().CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureCreatedAsync();
        await scope.ServiceProvider.GetRequiredService<ISettingsService>().LoadAsync();

        return new Rig(
            scope.ServiceProvider.GetRequiredService<IAuthService>(),
            scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>(),
            scope.ServiceProvider.GetRequiredService<AppDbContext>(),
            outbox,
            clock);
    }

    private static async Task CreateUserAsync(UserManager<ApplicationUser> users, bool active = true, bool mustChangePassword = false)
    {
        var user = new ApplicationUser
        {
            UserName = Email,
            Email = Email,
            FullName = "Ravi Requester",
            IsActive = active,
            MustChangePassword = mustChangePassword,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        Assert.True((await users.CreateAsync(user, Password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, Roles.Requester)).Succeeded);
    }

    private static Task<LoginResponse> LoginAsync(IAuthService auth, string email, string password) =>
        auth.LoginAsync(new LoginRequest(email, password), Client, CancellationToken.None);

    [Fact]
    public async Task Valid_credentials_return_a_token_and_the_user_without_any_password_data()
    {
        var (auth, users) = await CreateAsync();
        await CreateUserAsync(users);

        var response = await LoginAsync(auth, Email, Password);

        Assert.False(string.IsNullOrWhiteSpace(response.AccessToken));
        Assert.Equal("Requester", response.User.Role);
        Assert.DoesNotContain("assword", JsonSerializer.Serialize(response).Replace("MustChangePassword", string.Empty, StringComparison.Ordinal));
        Assert.False(response.User.MustChangePassword);
    }

    [Theory]
    [InlineData("ravi@helpdesk.local", "Wrong_Pass_1!")]
    [InlineData("nobody@helpdesk.local", "Test_Pass_1!")]
    public async Task Wrong_credentials_give_the_same_generic_401_message(string email, string password)
    {
        var (auth, users) = await CreateAsync();
        await CreateUserAsync(users);

        var exception = await Assert.ThrowsAsync<UnauthorizedException>(() => LoginAsync(auth, email, password));

        Assert.Equal(AuthService.SignInRefused, exception.Message);
    }

    [Fact]
    public async Task Inactive_account_gets_the_same_generic_401_message()
    {
        var (auth, users) = await CreateAsync();
        await CreateUserAsync(users, active: false);

        var exception = await Assert.ThrowsAsync<UnauthorizedException>(() => LoginAsync(auth, Email, Password));

        Assert.Equal(AuthService.SignInRefused, exception.Message);
    }

    [Fact]
    public async Task Fifth_failed_login_locks_the_account_and_every_answer_stays_the_same()
    {
        var rig = await CreateRigAsync();
        await CreateUserAsync(rig.Users);

        for (var attempt = 1; attempt <= 5; attempt++)
        {
            Assert.False(await rig.Users.IsLockedOutAsync(await UserAsync(rig)));
            var refused = await Assert.ThrowsAsync<UnauthorizedException>(() => LoginAsync(rig.Auth, Email, "Wrong_Pass_1!"));
            Assert.Equal(AuthService.SignInRefused, refused.Message);
        }

        Assert.True(await rig.Users.IsLockedOutAsync(await UserAsync(rig)));
        var correct = await Assert.ThrowsAsync<UnauthorizedException>(() => LoginAsync(rig.Auth, Email, Password));
        Assert.Equal(AuthService.SignInRefused, correct.Message);
    }

    [Fact]
    public async Task Every_refused_sign_in_takes_the_same_minimum_time_and_a_good_one_does_not_wait()
    {
        var rig = await CreateRigAsync();
        await CreateUserAsync(rig.Users);

        await LoginAsync(rig.Auth, Email, Password);
        Assert.Empty(rig.Clock.Waits);

        await Assert.ThrowsAsync<UnauthorizedException>(() => LoginAsync(rig.Auth, "nobody@helpdesk.local", "Wrong_Pass_1!"));
        for (var attempt = 1; attempt <= 6; attempt++)
        {
            await Assert.ThrowsAsync<UnauthorizedException>(() => LoginAsync(rig.Auth, Email, "Wrong_Pass_1!"));
        }

        Assert.Equal(Enumerable.Repeat(AuthService.MinimumRefusalTime, 7), rig.Clock.Waits);
    }

    [Fact]
    public async Task The_owner_gets_one_email_when_the_account_locks_and_none_before_or_after()
    {
        var rig = await CreateRigAsync();
        await CreateUserAsync(rig.Users);

        for (var attempt = 1; attempt <= 4; attempt++)
        {
            await Assert.ThrowsAsync<UnauthorizedException>(() => LoginAsync(rig.Auth, Email, "Wrong_Pass_1!"));
        }

        Assert.Empty(rig.Outbox.Sent);

        for (var attempt = 5; attempt <= 8; attempt++)
        {
            await Assert.ThrowsAsync<UnauthorizedException>(() => LoginAsync(rig.Auth, Email, "Wrong_Pass_1!"));
        }

        var email = Assert.Single(rig.Outbox.Sent);
        Assert.Equal(("AccountLocked", (await UserAsync(rig)).Id), (email.Event, email.RecipientId));
        Assert.Equal((Email, "Your HelpDesk account is locked"), (email.Message.To, email.Message.Subject));
        var body = email.Message.TextBody!;
        Assert.Contains("entered 5 times in a row", body);
        Assert.Contains("for 15 minutes", body);
        Assert.Contains("Reset your password: https://helpdesk.test/forgot-password", body);
        Assert.DoesNotContain("Wrong_Pass_1!", body);
        Assert.DoesNotContain("see the request", body);
    }

    [Theory]
    [InlineData(true, "nobody@helpdesk.local")]
    [InlineData(false, Email)]
    public async Task Repeated_attempts_on_an_unknown_or_inactive_account_email_nobody(bool active, string email)
    {
        var rig = await CreateRigAsync();
        await CreateUserAsync(rig.Users, active);

        for (var attempt = 1; attempt <= 6; attempt++)
        {
            var refused = await Assert.ThrowsAsync<UnauthorizedException>(() => LoginAsync(rig.Auth, email, "Wrong_Pass_1!"));
            Assert.Equal(AuthService.SignInRefused, refused.Message);
        }

        Assert.Empty(rig.Outbox.Sent);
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

    private static async Task<List<SignInEvent>> HistoryAsync(Rig rig) => await rig.Db.SignInEvents.AsNoTracking().OrderBy(item => item.Id).ToListAsync();

    [Fact]
    public async Task Every_attempt_leaves_one_line_that_says_how_it_ended_and_never_the_password()
    {
        var rig = await CreateRigAsync();
        await CreateUserAsync(rig.Users);
        var id = (await UserAsync(rig)).Id;

        await LoginAsync(rig.Auth, $" {Email} ", Password);
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            await Assert.ThrowsAsync<UnauthorizedException>(() => LoginAsync(rig.Auth, Email, "Wrong_Pass_1!"));
        }

        await Assert.ThrowsAsync<UnauthorizedException>(() => LoginAsync(rig.Auth, Email, Password));

        var history = await HistoryAsync(rig);
        Assert.Equal(
            [SignInOutcome.SignedIn, .. Enumerable.Repeat(SignInOutcome.WrongPassword, 4), SignInOutcome.AccountLocked, SignInOutcome.RefusedWhileLocked],
            history.Select(item => item.Outcome));
        Assert.All(history, item => Assert.Equal((id, Email, "203.0.113.7", "Chrome on Windows"), (item.UserId, item.Email, item.IpAddress, item.Device)));
        Assert.DoesNotContain("Pass_1!", JsonSerializer.Serialize(history));
    }

    [Theory]
    [InlineData(true, "nobody@helpdesk.local", SignInOutcome.UnknownAccount)]
    [InlineData(false, Email, SignInOutcome.InactiveAccount)]
    public async Task An_unknown_or_inactive_account_is_told_apart_in_the_history_only(bool active, string email, SignInOutcome outcome)
    {
        var rig = await CreateRigAsync();
        await CreateUserAsync(rig.Users, active);

        await Assert.ThrowsAsync<UnauthorizedException>(() => LoginAsync(rig.Auth, email, Password));

        var line = Assert.Single(await HistoryAsync(rig));
        Assert.Equal((outcome, email, outcome == SignInOutcome.InactiveAccount), (line.Outcome, line.Email, line.UserId is not null));
    }

    [Fact]
    public async Task A_history_that_cannot_be_written_does_not_keep_anyone_out()
    {
        var broken = new ServiceCollection().BuildServiceProvider();
        var recorder = new SignInRecorder(broken.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System, NullLogger<SignInRecorder>.Instance);

        await recorder.RecordAsync(1, Email, SignInOutcome.SignedIn, Client);
    }

    private const string NewPassword = "Fresh_Pass_2@";

    private static Task<LoginResponse> ChangeAsync(Rig rig, int userId, string current, string next) =>
        rig.Auth.ChangePasswordAsync(userId, new ChangePasswordRequest(current, next), CancellationToken.None);

    private static async Task<ApplicationUser> UserAsync(Rig rig) => (await rig.Users.FindByEmailAsync(Email))!;

    [Fact]
    public async Task Signing_in_with_a_password_an_Admin_chose_says_so_in_the_answer_and_in_the_profile()
    {
        var rig = await CreateRigAsync();
        await CreateUserAsync(rig.Users, mustChangePassword: true);

        var response = await LoginAsync(rig.Auth, Email, Password);

        Assert.True(response.User.MustChangePassword);
        Assert.True((await rig.Auth.GetProfileAsync(response.User.Id, "Requester", CancellationToken.None)).MustChangePassword);
    }

    [Fact]
    public async Task Choosing_a_password_replaces_it_clears_the_flag_and_answers_with_a_fresh_token()
    {
        var rig = await CreateRigAsync();
        await CreateUserAsync(rig.Users, mustChangePassword: true);
        var user = await UserAsync(rig);
        var stampBefore = user.SecurityStamp;

        var response = await ChangeAsync(rig, user.Id, Password, NewPassword);

        Assert.False(response.User.MustChangePassword);
        Assert.False(string.IsNullOrWhiteSpace(response.AccessToken));
        var stored = await UserAsync(rig);
        Assert.False(stored.MustChangePassword);
        Assert.NotNull(stored.UpdatedAt);
        Assert.NotEqual(stampBefore, stored.SecurityStamp);
        var token = new JsonWebTokenHandler().ReadJsonWebToken(response.AccessToken);
        Assert.Equal(stored.SecurityStamp, token.GetClaim(AppClaims.SecurityStamp).Value);
        await LoginAsync(rig.Auth, Email, NewPassword);
        await Assert.ThrowsAsync<UnauthorizedException>(() => LoginAsync(rig.Auth, Email, Password));
    }

    [Theory]
    [InlineData(true, "Chose their own password in place of the one an Admin set.")]
    [InlineData(false, "Changed their own password.")]
    public async Task Choosing_a_password_leaves_one_audit_line_and_never_the_password(bool wasTemporary, string detail)
    {
        var rig = await CreateRigAsync();
        await CreateUserAsync(rig.Users, mustChangePassword: wasTemporary);
        var user = await UserAsync(rig);

        await ChangeAsync(rig, user.Id, Password, NewPassword);

        var entry = Assert.Single(await rig.Db.AuditEntries.ToListAsync());
        Assert.Equal((AuditActions.PasswordChanged, user.Id, user.Id, detail), (entry.Action, entry.ActorId, entry.TargetUserId, entry.Detail));
        Assert.DoesNotContain(NewPassword, entry.Detail);
        Assert.DoesNotContain(Password, entry.Detail);
    }

    [Fact]
    public async Task A_wrong_current_password_changes_nothing_and_counts_toward_the_lock()
    {
        var rig = await CreateRigAsync();
        await CreateUserAsync(rig.Users, mustChangePassword: true);
        var user = await UserAsync(rig);

        for (var attempt = 1; attempt <= 4; attempt++)
        {
            var refused = await Assert.ThrowsAsync<ValidationException>(() => ChangeAsync(rig, user.Id, "Wrong_Pass_1!", NewPassword));
            Assert.Equal("currentPassword", char.ToLowerInvariant(refused.Errors.Single().PropertyName[0]) + refused.Errors.Single().PropertyName[1..]);
        }

        var locked = await Assert.ThrowsAsync<ForbiddenException>(() => ChangeAsync(rig, user.Id, "Wrong_Pass_1!", NewPassword));
        Assert.Contains("locked", locked.Message);
        await Assert.ThrowsAsync<ForbiddenException>(() => ChangeAsync(rig, user.Id, Password, NewPassword));
        Assert.Equal("AccountLocked", Assert.Single(rig.Outbox.Sent).Event);

        var stored = await UserAsync(rig);
        Assert.True(stored.MustChangePassword);
        Assert.True(await rig.Users.CheckPasswordAsync(stored, Password));
        Assert.Empty(rig.Db.AuditEntries);
    }

    [Fact]
    public async Task The_right_current_password_resets_the_failed_count()
    {
        var rig = await CreateRigAsync();
        await CreateUserAsync(rig.Users);
        var user = await UserAsync(rig);

        for (var attempt = 1; attempt <= 3; attempt++)
        {
            await Assert.ThrowsAsync<ValidationException>(() => ChangeAsync(rig, user.Id, "Wrong_Pass_1!", NewPassword));
        }

        await ChangeAsync(rig, user.Id, Password, NewPassword);

        for (var attempt = 1; attempt <= 4; attempt++)
        {
            await Assert.ThrowsAsync<UnauthorizedException>(() => LoginAsync(rig.Auth, Email, "Wrong_Pass_1!"));
        }
    }

    [Fact]
    public async Task A_new_password_the_rules_refuse_changes_nothing()
    {
        var rig = await CreateRigAsync();
        await CreateUserAsync(rig.Users, mustChangePassword: true);
        var user = await UserAsync(rig);

        var refused = await Assert.ThrowsAsync<ValidationException>(() => ChangeAsync(rig, user.Id, Password, "short"));

        Assert.Equal("NewPassword", refused.Errors.Single().PropertyName, ignoreCase: true);
        var stored = await UserAsync(rig);
        Assert.True(stored.MustChangePassword);
        Assert.True(await rig.Users.CheckPasswordAsync(stored, Password));
        Assert.Empty(rig.Db.AuditEntries);
    }

    [Fact]
    public async Task An_inactive_or_unknown_account_cannot_choose_a_password()
    {
        var rig = await CreateRigAsync();
        await CreateUserAsync(rig.Users, active: false);
        var user = await UserAsync(rig);

        await Assert.ThrowsAsync<UnauthorizedException>(() => ChangeAsync(rig, user.Id, Password, NewPassword));
        await Assert.ThrowsAsync<UnauthorizedException>(() => ChangeAsync(rig, 9999, Password, NewPassword));
    }

    [Fact]
    public async Task Signing_out_remembers_the_token_until_it_would_expire_anyway_and_forgets_older_ones()
    {
        var rig = await CreateRigAsync();
        rig.Db.RevokedTokens.Add(new RevokedToken { TokenId = "old", ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-5) });
        await rig.Db.SaveChangesAsync();
        var expires = DateTimeOffset.UtcNow.AddMinutes(30);

        await rig.Auth.LogoutAsync("tok-1", expires, CancellationToken.None);
        await rig.Auth.LogoutAsync("tok-1", expires, CancellationToken.None);

        var row = Assert.Single(await rig.Db.RevokedTokens.ToListAsync());
        Assert.Equal("tok-1", row.TokenId);
        Assert.True(row.ExpiresAt >= expires);
    }

    [Fact]
    public async Task Signing_out_counts_even_when_somebody_else_is_clearing_the_same_expired_entries()
    {
        var interceptor = new RemovedByAnotherCall();
        var rig = await CreateRigAsync(interceptor);
        rig.Db.RevokedTokens.Add(new RevokedToken { TokenId = "old", ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-5) });
        await rig.Db.SaveChangesAsync();
        interceptor.Active = true;

        await rig.Auth.LogoutAsync("tok-1", DateTimeOffset.UtcNow.AddMinutes(30), CancellationToken.None);

        Assert.Equal(1, interceptor.Refused);
        Assert.True(await rig.Db.RevokedTokens.AsNoTracking().AnyAsync(token => token.TokenId == "tok-1"));
    }
}
