namespace HelpDesk.Api.Common.Errors;

public abstract class AppException(string message) : Exception(message);

public sealed class NotFoundException(string message) : AppException(message);

/// <summary>A clash with what is already stored. When a field is given, the answer also names that field (a duplicate email).</summary>
public sealed class ConflictException(string message, string? field = null) : AppException(message)
{
    public string? Field { get; } = field;
}

public sealed class ForbiddenException(string message) : AppException(message);

public sealed class UnauthorizedException(string message) : AppException(message);

/// <summary>The account still has the password an Admin chose, so only choosing its own is allowed. The answer carries a code the web app recognises.</summary>
public sealed class PasswordChangeRequiredException() : AppException("Choose your own password before you continue.")
{
    public const string Code = "password_change_required";
}
