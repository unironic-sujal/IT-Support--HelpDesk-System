using HelpDesk.Api.Common.Errors;

namespace HelpDesk.Api.Infrastructure.Auth;

/// <summary>
/// Marks an endpoint that a person who still has to choose their own password may use: reading who they are, choosing the
/// password and signing out. Every other endpoint answers 403 until they have chosen one.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class AllowWhenPasswordChangeRequiredAttribute : Attribute;

/// <summary>
/// Keeps an account that was given a first or temporary password from doing anything but choosing its own. The flag comes from the
/// database on every request (see <see cref="AuthServiceCollectionExtensions"/>), so it cannot be skipped by keeping an old token.
/// </summary>
public sealed class PasswordChangeRequiredMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        var mustChange = context.User.HasClaim(AppClaims.PasswordChangeRequired, AppClaims.True);
        if (mustChange && context.GetEndpoint()?.Metadata.GetMetadata<AllowWhenPasswordChangeRequiredAttribute>() is null)
        {
            throw new PasswordChangeRequiredException();
        }

        return next(context);
    }
}
