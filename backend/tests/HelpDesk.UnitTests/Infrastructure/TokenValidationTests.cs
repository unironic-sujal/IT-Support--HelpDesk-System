using System.Security.Claims;
using System.Text;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Infrastructure.Auth;
using HelpDesk.Api.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace HelpDesk.UnitTests.Infrastructure;

/// <summary>A token is only as good as the account behind it: it is checked against the database on every request.</summary>
public class TokenValidationTests
{
    private const string Password = "Test_Pass_1!";
    private const string SigningKey = "kkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkk";

    private sealed class Rig
    {
        public required IServiceProvider Services { get; init; }

        public required UserManager<ApplicationUser> Users { get; init; }

        public required AppDbContext Db { get; init; }

        public required ApplicationUser Ravi { get; init; }
    }

    private static async Task<Rig> CreateAsync(bool mustChangePassword = false)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:SigningKey"] = SigningKey })
            .Build();

        var databaseName = Guid.NewGuid().ToString();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(databaseName));
        services.AddSingleton<ISettingsService, SettingsService>();
        services.AddHelpDeskIdentity();
        services.AddHelpDeskAuth(configuration);

        var scope = services.BuildServiceProvider().CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        await scope.ServiceProvider.GetRequiredService<ISettingsService>().LoadAsync();

        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var ravi = new ApplicationUser
        {
            UserName = "ravi@helpdesk.local",
            Email = "ravi@helpdesk.local",
            FullName = "Ravi Requester",
            MustChangePassword = mustChangePassword,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        Assert.True((await users.CreateAsync(ravi, Password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(ravi, Roles.Requester)).Succeeded);

        return new Rig { Services = scope.ServiceProvider, Users = users, Db = db, Ravi = ravi };
    }

    private static async Task<ClaimsPrincipal> SignInAsync(Rig rig)
    {
        var token = rig.Services.GetRequiredService<IJwtTokenService>().Issue(rig.Ravi, Roles.Requester);
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token.AccessToken, new TokenValidationParameters
        {
            ValidIssuer = "HelpDesk.Api",
            ValidAudience = "HelpDesk.Web",
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey)),
        });
        Assert.True(result.IsValid);
        return new ClaimsPrincipal(result.ClaimsIdentity);
    }

    /// <summary>Runs the check the API runs on every request and says why it refused, or null when the token is accepted.</summary>
    private static async Task<string?> CheckAsync(Rig rig, ClaimsPrincipal principal)
    {
        var options = rig.Services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(JwtBearerDefaults.AuthenticationScheme);
        var context = new TokenValidatedContext(
            new DefaultHttpContext { RequestServices = rig.Services },
            new AuthenticationScheme(JwtBearerDefaults.AuthenticationScheme, null, typeof(JwtBearerHandler)),
            options)
        {
            Principal = principal,
        };

        await options.Events.OnTokenValidated(context);

        return context.Result?.Failure?.Message;
    }

    [Fact]
    public async Task A_fresh_token_of_an_active_account_is_accepted()
    {
        var rig = await CreateAsync();
        var principal = await SignInAsync(rig);

        Assert.Null(await CheckAsync(rig, principal));
        Assert.False(principal.HasClaim(claim => claim.Type == AppClaims.PasswordChangeRequired));
    }

    [Fact]
    public async Task A_token_of_an_account_that_must_choose_a_password_is_marked_for_the_gate()
    {
        var rig = await CreateAsync(mustChangePassword: true);
        var principal = await SignInAsync(rig);

        Assert.Null(await CheckAsync(rig, principal));
        Assert.True(principal.HasClaim(AppClaims.PasswordChangeRequired, AppClaims.True));
    }

    [Fact]
    public async Task The_mark_is_never_taken_from_the_token_itself()
    {
        var rig = await CreateAsync();
        var principal = await SignInAsync(rig);
        ((ClaimsIdentity)principal.Identity!).AddClaim(new Claim(AppClaims.PasswordChangeRequired, "false"));

        Assert.Null(await CheckAsync(rig, principal));
        Assert.False(principal.HasClaim(AppClaims.PasswordChangeRequired, AppClaims.True));
    }

    [Fact]
    public async Task A_new_password_ends_every_token_issued_before_it()
    {
        var rig = await CreateAsync();
        var before = await SignInAsync(rig);

        Assert.True((await rig.Users.ChangePasswordAsync(rig.Ravi, Password, "Other_Pass_2@")).Succeeded);

        Assert.Contains("password", await CheckAsync(rig, before));
        Assert.Null(await CheckAsync(rig, await SignInAsync(rig)));
    }

    [Fact]
    public async Task A_token_that_was_signed_out_is_refused_and_others_of_the_same_person_are_not()
    {
        var rig = await CreateAsync();
        var first = await SignInAsync(rig);
        var second = await SignInAsync(rig);
        rig.Db.RevokedTokens.Add(new RevokedToken { TokenId = first.FindFirst(AppClaims.TokenId)!.Value, ExpiresAt = DateTimeOffset.UtcNow.AddHours(1) });
        await rig.Db.SaveChangesAsync();

        Assert.Contains("signed out", await CheckAsync(rig, first));
        Assert.Null(await CheckAsync(rig, second));
    }

    [Fact]
    public async Task A_token_without_a_security_stamp_such_as_one_from_before_the_stamp_was_added_is_refused()
    {
        var rig = await CreateAsync();
        var principal = await SignInAsync(rig);
        var identity = (ClaimsIdentity)principal.Identity!;
        identity.RemoveClaim(identity.FindFirst(AppClaims.SecurityStamp));

        Assert.NotNull(await CheckAsync(rig, principal));
    }

    [Fact]
    public async Task A_token_without_an_id_is_refused()
    {
        var rig = await CreateAsync();
        var principal = await SignInAsync(rig);
        var identity = (ClaimsIdentity)principal.Identity!;
        identity.RemoveClaim(identity.FindFirst(AppClaims.TokenId));

        Assert.NotNull(await CheckAsync(rig, principal));
    }

    [Fact]
    public async Task A_changed_role_ends_the_token_at_once()
    {
        var rig = await CreateAsync();
        var principal = await SignInAsync(rig);

        await rig.Users.RemoveFromRoleAsync(rig.Ravi, Roles.Requester);
        await rig.Users.AddToRoleAsync(rig.Ravi, Roles.Admin);

        Assert.NotNull(await CheckAsync(rig, principal));
    }

    [Fact]
    public async Task A_deactivated_account_ends_the_token_at_once()
    {
        var rig = await CreateAsync();
        var principal = await SignInAsync(rig);

        rig.Ravi.IsActive = false;
        await rig.Users.UpdateAsync(rig.Ravi);

        Assert.NotNull(await CheckAsync(rig, principal));
    }
}
