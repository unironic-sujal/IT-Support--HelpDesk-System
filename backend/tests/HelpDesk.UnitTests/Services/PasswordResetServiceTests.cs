using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using FluentValidation;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Infrastructure.Auth;
using HelpDesk.Api.Infrastructure.Email;
using HelpDesk.Api.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace HelpDesk.UnitTests.Services;

public partial class PasswordResetServiceTests
{
    private const string Password = "Test_Pass_1!";
    private const string NewPassword = "Fresh_Pass_2@";
    private const string Email = "ravi@helpdesk.local";

    private sealed class Rig
    {
        public required PasswordResetService Service { get; init; }

        public required UserManager<ApplicationUser> Users { get; init; }

        public required AppDbContext Db { get; init; }

        public required FakeTimeProvider Clock { get; init; }

        public required RecordingOutbox Outbox { get; init; }

        public required ServiceProvider Root { get; init; }

        public async Task<ApplicationUser> UserAsync() => (await Users.FindByEmailAsync(Email))!;

        /// <summary>Asks for a link and returns the token from the email that was queued.</summary>
        public async Task<string> RequestLinkAsync()
        {
            var before = Outbox.Sent.Count;
            await Service.RequestAsync(Email, CancellationToken.None);
            Assert.Equal(before + 1, Outbox.Sent.Count);
            return TokenIn(Outbox.Sent[^1].Message.TextBody!);
        }

        public Task CompleteAsync(string token, string password = NewPassword) => Service.CompleteAsync(token, password, CancellationToken.None);
    }

    private static async Task<Rig> CreateAsync(bool active = true, RemovedByAnotherCall? interceptor = null)
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
        var databaseName = Guid.NewGuid().ToString();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(clock);
        services.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(databaseName).AddInterceptors(interceptor ?? new RemovedByAnotherCall()));
        services.AddHelpDeskIdentity();

        var root = services.BuildServiceProvider();
        var scope = root.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();

        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser { UserName = Email, Email = Email, FullName = "Ravi Requester", IsActive = active, MustChangePassword = true, CreatedAt = clock.GetUtcNow() };
        Assert.True((await users.CreateAsync(user, Password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, Roles.Requester)).Succeeded);

        var outbox = new RecordingOutbox();
        var service = new PasswordResetService(
            users,
            db,
            outbox,
            Options.Create(new NotificationOptions { PublicBaseUrl = "https://helpdesk.test/" }),
            clock,
            NullLogger<PasswordResetService>.Instance);

        return new Rig { Service = service, Users = users, Db = db, Clock = clock, Outbox = outbox, Root = root };
    }

    [GeneratedRegex("#token=([A-Za-z0-9_-]+)")]
    private static partial Regex TokenPattern();

    private static string TokenIn(string body) => TokenPattern().Match(body).Groups[1].Value;

    private static string HashOf(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    private static async Task<ValidationException> Refused(Task task) => await Assert.ThrowsAsync<ValidationException>(() => task);

    private static string FieldOf(ValidationException exception) => exception.Errors.Single().PropertyName;

    // Asking for a link

    [Fact]
    public async Task An_active_account_gets_an_email_with_a_link_and_only_the_hash_of_its_token_is_kept()
    {
        var rig = await CreateAsync();

        await rig.Service.RequestAsync("  RAVI@helpdesk.local ", CancellationToken.None);

        var email = Assert.Single(rig.Outbox.Sent);
        var user = await rig.UserAsync();
        Assert.Equal(("PasswordReset", user.Id), (email.Event, email.RecipientId));
        Assert.Equal((Email, "Reset your HelpDesk password"), (email.Message.To, email.Message.Subject));

        var token = TokenIn(email.Message.TextBody!);
        Assert.Equal(43, token.Length);
        Assert.Contains($"https://helpdesk.test/reset-password#token={token}", email.Message.HtmlBody);

        var stored = Assert.Single(await rig.Db.PasswordResetTokens.ToListAsync());
        Assert.Equal(HashOf(token), stored.TokenHash);
        Assert.DoesNotContain(token, stored.TokenHash);
        Assert.Equal((user.Id, rig.Clock.GetUtcNow(), rig.Clock.GetUtcNow().AddMinutes(30), (DateTimeOffset?)null), (stored.UserId, stored.CreatedAt, stored.ExpiresAt, stored.UsedAt));
    }

    [Fact]
    public async Task The_email_says_how_long_the_link_works_and_has_its_own_footer()
    {
        var rig = await CreateAsync();

        await rig.RequestLinkAsync();

        var html = rig.Outbox.Sent.Single().Message.HtmlBody;
        Assert.Contains("30 minutes", html);
        Assert.Contains("works once", html);
        Assert.Contains("Never pass this link on", html);
        Assert.DoesNotContain("You need to sign in to see the request", html);
    }

    [Fact]
    public async Task An_unknown_address_gets_no_email_and_leaves_no_trace()
    {
        var rig = await CreateAsync();

        await rig.Service.RequestAsync("nobody@helpdesk.local", CancellationToken.None);

        Assert.Empty(rig.Outbox.Sent);
        Assert.Empty(rig.Db.PasswordResetTokens);
    }

    [Fact]
    public async Task A_deactivated_account_gets_no_email()
    {
        var rig = await CreateAsync(active: false);

        await rig.Service.RequestAsync(Email, CancellationToken.None);

        Assert.Empty(rig.Outbox.Sent);
        Assert.Empty(rig.Db.PasswordResetTokens);
    }

    [Fact]
    public async Task Asking_again_within_two_minutes_sends_nothing_new()
    {
        var rig = await CreateAsync();
        await rig.RequestLinkAsync();

        rig.Clock.Advance(TimeSpan.FromSeconds(119));
        await rig.Service.RequestAsync(Email, CancellationToken.None);

        Assert.Single(rig.Outbox.Sent);
        Assert.Single(rig.Db.PasswordResetTokens);
    }

    [Fact]
    public async Task Asking_twice_at_once_for_a_new_link_is_not_an_error_and_sends_no_second_email()
    {
        var interceptor = new RemovedByAnotherCall();
        var rig = await CreateAsync(interceptor: interceptor);
        await rig.RequestLinkAsync();
        rig.Clock.Advance(TimeSpan.FromMinutes(3));
        interceptor.Active = true;

        await rig.Service.RequestAsync(Email, CancellationToken.None);

        Assert.Equal(1, interceptor.Refused);
        Assert.Single(rig.Outbox.Sent);
    }

    [Fact]
    public async Task A_new_link_replaces_the_one_sent_before()
    {
        var rig = await CreateAsync();
        var first = await rig.RequestLinkAsync();

        rig.Clock.Advance(PasswordResetService.ResendAfter + TimeSpan.FromSeconds(1));
        var second = await rig.RequestLinkAsync();

        Assert.NotEqual(first, second);
        Assert.Equal(HashOf(second), Assert.Single(await rig.Db.PasswordResetTokens.ToListAsync()).TokenHash);
        Assert.Equal("token", FieldOf(await Refused(rig.CompleteAsync(first))), ignoreCase: true);
        await rig.CompleteAsync(second);
    }

    [Fact]
    public async Task Rows_long_past_their_expiry_are_removed_when_the_next_link_is_asked_for()
    {
        var rig = await CreateAsync();
        var other = new ApplicationUser { UserName = "sam@helpdesk.local", Email = "sam@helpdesk.local", FullName = "Sam Assignee", IsActive = true, CreatedAt = rig.Clock.GetUtcNow() };
        Assert.True((await rig.Users.CreateAsync(other, Password)).Succeeded);
        rig.Db.PasswordResetTokens.Add(new PasswordResetToken
        {
            UserId = other.Id,
            TokenHash = HashOf("old"),
            CreatedAt = rig.Clock.GetUtcNow(),
            ExpiresAt = rig.Clock.GetUtcNow().AddMinutes(30),
            UsedAt = rig.Clock.GetUtcNow().AddMinutes(5),
        });
        await rig.Db.SaveChangesAsync();

        rig.Clock.Advance(TimeSpan.FromDays(2));
        await rig.RequestLinkAsync();

        Assert.Equal(rig.Db.PasswordResetTokens.Single().UserId, (await rig.UserAsync()).Id);
    }

    // Choosing a password

    [Fact]
    public async Task Choosing_a_password_with_the_link_sets_it_and_ends_the_old_one()
    {
        var rig = await CreateAsync();
        var token = await rig.RequestLinkAsync();
        var stampBefore = (await rig.UserAsync()).SecurityStamp;

        await rig.CompleteAsync(token);

        var user = await rig.UserAsync();
        Assert.True(await rig.Users.CheckPasswordAsync(user, NewPassword));
        Assert.False(await rig.Users.CheckPasswordAsync(user, Password));
        Assert.NotEqual(stampBefore, user.SecurityStamp);
        Assert.False(user.MustChangePassword);
        Assert.Equal(rig.Clock.GetUtcNow(), user.UpdatedAt);
    }

    [Fact]
    public async Task Choosing_a_password_clears_a_lockout()
    {
        var rig = await CreateAsync();
        var token = await rig.RequestLinkAsync();
        for (var failure = 0; failure < 5; failure++)
        {
            await rig.Users.AccessFailedAsync(await rig.UserAsync());
        }

        Assert.True(await rig.Users.IsLockedOutAsync(await rig.UserAsync()));

        await rig.CompleteAsync(token);

        var user = await rig.UserAsync();
        Assert.False(await rig.Users.IsLockedOutAsync(user));
        Assert.Equal(0, user.AccessFailedCount);
    }

    [Fact]
    public async Task Choosing_a_password_leaves_one_audit_line_and_never_the_password_or_the_token()
    {
        var rig = await CreateAsync();
        var token = await rig.RequestLinkAsync();

        await rig.CompleteAsync(token);

        var user = await rig.UserAsync();
        var entry = Assert.Single(await rig.Db.AuditEntries.ToListAsync());
        Assert.Equal((AuditActions.PasswordReset, user.Id, user.Id), (entry.Action, entry.ActorId, entry.TargetUserId));
        Assert.DoesNotContain(NewPassword, entry.Detail);
        Assert.DoesNotContain(Password, entry.Detail);
        Assert.DoesNotContain(token, entry.Detail);
    }

    [Fact]
    public async Task A_link_works_once()
    {
        var rig = await CreateAsync();
        var token = await rig.RequestLinkAsync();
        await rig.CompleteAsync(token);

        var refused = await Refused(rig.CompleteAsync(token, "Another_Pass_3#"));

        Assert.Equal("token", FieldOf(refused), ignoreCase: true);
        Assert.True(await rig.Users.CheckPasswordAsync(await rig.UserAsync(), NewPassword));
        Assert.NotNull(Assert.Single(await rig.Db.PasswordResetTokens.ToListAsync()).UsedAt);
    }

    [Fact]
    public async Task A_link_stops_working_after_thirty_minutes()
    {
        var rig = await CreateAsync();
        var token = await rig.RequestLinkAsync();

        rig.Clock.Advance(PasswordResetService.LinkLifetime + TimeSpan.FromSeconds(1));

        Assert.Equal("token", FieldOf(await Refused(rig.CompleteAsync(token))), ignoreCase: true);
        Assert.True(await rig.Users.CheckPasswordAsync(await rig.UserAsync(), Password));
    }

    [Fact]
    public async Task A_link_still_works_in_its_last_minute()
    {
        var rig = await CreateAsync();
        var token = await rig.RequestLinkAsync();

        rig.Clock.Advance(PasswordResetService.LinkLifetime - TimeSpan.FromMinutes(1));

        await rig.CompleteAsync(token);
    }

    [Fact]
    public async Task An_invented_token_is_refused_with_the_same_message_as_an_expired_one()
    {
        var rig = await CreateAsync();
        var expired = await rig.RequestLinkAsync();
        rig.Clock.Advance(TimeSpan.FromHours(1));

        var invented = await Refused(rig.CompleteAsync("not-a-token-that-was-ever-sent"));
        var late = await Refused(rig.CompleteAsync(expired));

        Assert.Equal(invented.Errors.Single().ErrorMessage, late.Errors.Single().ErrorMessage);
    }

    [Fact]
    public async Task A_password_the_rules_refuse_leaves_the_link_working_and_the_old_password_in_place()
    {
        var rig = await CreateAsync();
        var token = await rig.RequestLinkAsync();

        var refused = await Refused(rig.CompleteAsync(token, "short"));

        Assert.Equal("newPassword", FieldOf(refused), ignoreCase: true);
        Assert.True(await rig.Users.CheckPasswordAsync(await rig.UserAsync(), Password));
        Assert.Null(Assert.Single(await rig.Db.PasswordResetTokens.ToListAsync()).UsedAt);
        Assert.Empty(rig.Db.AuditEntries);

        await rig.CompleteAsync(token);
        Assert.True(await rig.Users.CheckPasswordAsync(await rig.UserAsync(), NewPassword));
    }

    [Fact]
    public async Task An_account_deactivated_after_the_link_was_sent_cannot_use_it()
    {
        var rig = await CreateAsync();
        var token = await rig.RequestLinkAsync();
        var user = await rig.UserAsync();
        user.IsActive = false;
        await rig.Users.UpdateAsync(user);

        Assert.Equal("token", FieldOf(await Refused(rig.CompleteAsync(token))), ignoreCase: true);
        Assert.True(await rig.Users.CheckPasswordAsync(await rig.UserAsync(), Password));
    }

    [Fact]
    public async Task Two_people_using_the_same_link_at_the_same_moment_cannot_both_win()
    {
        var rig = await CreateAsync();
        await rig.RequestLinkAsync();

        // Two requests that both found the link unused, each with a context of its own.
        using var otherScope = rig.Root.CreateScope();
        var otherDb = otherScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var mine = await rig.Db.PasswordResetTokens.SingleAsync();
        var theirs = await otherDb.PasswordResetTokens.SingleAsync();

        mine.UsedAt = rig.Clock.GetUtcNow();
        await rig.Db.SaveChangesAsync();
        theirs.UsedAt = rig.Clock.GetUtcNow();

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => otherDb.SaveChangesAsync());
    }
}
