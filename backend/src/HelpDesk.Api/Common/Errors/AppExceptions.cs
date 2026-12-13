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
