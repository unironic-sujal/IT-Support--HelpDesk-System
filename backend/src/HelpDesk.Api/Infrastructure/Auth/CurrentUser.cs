using System.Globalization;
using System.Security.Claims;

namespace HelpDesk.Api.Infrastructure.Auth;

public interface ICurrentUser
{
    int Id { get; }

    string Email { get; }

    string FullName { get; }

    string Role { get; }
}

public sealed class CurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private ClaimsPrincipal Principal =>
        accessor.HttpContext?.User ?? throw new InvalidOperationException("There is no signed-in user in this context.");

    public int Id => int.Parse(ClaimValue(AppClaims.Subject), CultureInfo.InvariantCulture);

    public string Email => ClaimValue(AppClaims.Email);

    public string FullName => ClaimValue(AppClaims.Name);

    public string Role => ClaimValue(AppClaims.Role);

    private string ClaimValue(string type) =>
        Principal.FindFirst(type)?.Value ?? throw new InvalidOperationException($"The token has no {type} claim.");
}
