using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Auth;
using HelpDesk.Api.Infrastructure.Security;
using HelpDesk.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace HelpDesk.Api.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController(IAuthService auth, IPasswordResetService passwordReset, ICurrentUser currentUser) : ControllerBase
{
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    [HttpPost("login")]
    [ProducesResponseType<LoginResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<LoginResponse>> Login([FromBody] LoginRequest request, CancellationToken cancellationToken) =>
        Ok(await auth.LoginAsync(request, SignInClient.From(HttpContext), cancellationToken));

    [AllowWhenPasswordChangeRequired]
    [HttpGet("me")]
    [ProducesResponseType<AuthUserDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<AuthUserDto>> Me(CancellationToken cancellationToken) =>
        Ok(await auth.GetProfileAsync(currentUser.Id, currentUser.Role, cancellationToken));

    /// <summary>The signed-in person chooses a password. It ends every other session and answers with a fresh token for this one.</summary>
    [AllowWhenPasswordChangeRequired]
    [EnableRateLimiting("login")]
    [HttpPost("change-password")]
    [ProducesResponseType<LoginResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<LoginResponse>> ChangePassword([FromBody] ChangePasswordRequest request, CancellationToken cancellationToken) =>
        Ok(await auth.ChangePasswordAsync(currentUser.Id, request, cancellationToken));

    /// <summary>
    /// Sends a link for choosing a new password to the address, if an active account has it. The answer is the same either way, so
    /// the endpoint cannot be used to find out who has an account.
    /// </summary>
    [AllowAnonymous]
    [EnableRateLimiting(SecurityServiceCollectionExtensions.ResetRateLimitPolicy)]
    [HttpPost("forgot-password")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordRequest request, CancellationToken cancellationToken)
    {
        await passwordReset.RequestAsync(request.Email, cancellationToken);
        return Accepted();
    }

    /// <summary>Chooses a new password with the token of an emailed link. The link works once; every open session of the account ends.</summary>
    [AllowAnonymous]
    [EnableRateLimiting(SecurityServiceCollectionExtensions.ResetRateLimitPolicy)]
    [HttpPost("reset-password")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest request, CancellationToken cancellationToken)
    {
        await passwordReset.CompleteAsync(request.Token, request.NewPassword, cancellationToken);
        return NoContent();
    }

    /// <summary>Ends the token this request signed in with, so it cannot be used again even before it expires.</summary>
    [AllowWhenPasswordChangeRequired]
    [HttpPost("logout")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        await auth.LogoutAsync(currentUser.TokenId, currentUser.TokenExpiresAt, cancellationToken);
        return NoContent();
    }
}
