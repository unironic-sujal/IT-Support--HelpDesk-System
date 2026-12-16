using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Auth;
using HelpDesk.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace HelpDesk.Api.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController(IAuthService auth, ICurrentUser currentUser) : ControllerBase
{
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    [HttpPost("login")]
    [ProducesResponseType<LoginResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<LoginResponse>> Login([FromBody] LoginRequest request, CancellationToken cancellationToken) =>
        Ok(await auth.LoginAsync(request, cancellationToken));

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
