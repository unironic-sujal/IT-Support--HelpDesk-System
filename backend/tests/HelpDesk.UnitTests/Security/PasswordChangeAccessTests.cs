using System.Reflection;
using System.Security.Claims;
using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Controllers;
using HelpDesk.Api.Infrastructure.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Xunit;

namespace HelpDesk.UnitTests.Security;

/// <summary>An account that still has the password an Admin chose may only read who it is, choose its own password and sign out.</summary>
public class PasswordChangeAccessTests
{
    [Fact]
    public void Only_these_actions_are_open_to_an_account_that_must_still_choose_a_password()
    {
        var open = typeof(Program).Assembly.GetTypes()
            .Where(type => !type.IsAbstract)
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(method => method.GetCustomAttribute<AllowWhenPasswordChangeRequiredAttribute>() is not null || type.GetCustomAttribute<AllowWhenPasswordChangeRequiredAttribute>() is not null)
                .Select(method => $"{type.Name}.{method.Name}"))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(
            [$"{nameof(AuthController)}.{nameof(AuthController.ChangePassword)}", $"{nameof(AuthController)}.{nameof(AuthController.Logout)}", $"{nameof(AuthController)}.{nameof(AuthController.Me)}"],
            open);
    }

    private static async Task<bool> PassesAsync(bool mustChange, bool endpointIsOpen, bool signedIn = true)
    {
        var reached = false;
        var middleware = new PasswordChangeRequiredMiddleware(_ =>
        {
            reached = true;
            return Task.CompletedTask;
        });

        var context = new DefaultHttpContext();
        if (signedIn)
        {
            var claims = new List<Claim> { new(AppClaims.Subject, "7") };
            if (mustChange)
            {
                claims.Add(new Claim(AppClaims.PasswordChangeRequired, AppClaims.True));
            }

            context.User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
        }

        object[] metadata = endpointIsOpen ? [new AllowWhenPasswordChangeRequiredAttribute()] : [];
        context.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(metadata), "test"));

        await middleware.InvokeAsync(context);
        return reached;
    }

    [Fact]
    public async Task An_account_that_must_choose_a_password_is_stopped_on_every_other_endpoint()
    {
        await Assert.ThrowsAsync<PasswordChangeRequiredException>(() => PassesAsync(mustChange: true, endpointIsOpen: false));
    }

    [Fact]
    public async Task An_account_that_must_choose_a_password_can_still_use_the_open_endpoints()
    {
        Assert.True(await PassesAsync(mustChange: true, endpointIsOpen: true));
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    public async Task Everyone_else_is_not_held_back(bool mustChange, bool endpointIsOpen, bool signedIn)
    {
        Assert.True(await PassesAsync(mustChange, endpointIsOpen, signedIn));
    }

    [Fact]
    public async Task An_endpoint_that_is_not_found_is_stopped_too_for_an_account_that_must_choose_a_password()
    {
        var middleware = new PasswordChangeRequiredMiddleware(_ => Task.CompletedTask);
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(AppClaims.PasswordChangeRequired, AppClaims.True)], "test")),
        };

        await Assert.ThrowsAsync<PasswordChangeRequiredException>(() => middleware.InvokeAsync(context));
    }

    [Fact]
    public void The_current_user_knows_the_id_and_the_expiry_of_the_token_it_signed_in_with()
    {
        var expires = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
        var identity = new ClaimsIdentity(
            [new Claim(AppClaims.TokenId, "abc"), new Claim(AppClaims.Expires, expires.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture))],
            "test");
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) } };

        var sut = new CurrentUser(accessor);

        Assert.Equal("abc", sut.TokenId);
        Assert.Equal(expires, sut.TokenExpiresAt);
    }
}
