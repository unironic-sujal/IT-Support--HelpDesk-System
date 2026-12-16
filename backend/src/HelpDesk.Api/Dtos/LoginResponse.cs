namespace HelpDesk.Api.Dtos;

/// <summary>Who is signed in. <c>MustChangePassword</c> is true while the password is one an Admin chose.</summary>
public sealed record AuthUserDto(int Id, string Email, string FullName, string Role, string? Department, bool MustChangePassword);

public sealed record LoginResponse(string AccessToken, DateTimeOffset ExpiresAtUtc, AuthUserDto User);
