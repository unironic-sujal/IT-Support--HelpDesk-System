namespace HelpDesk.Api.Dtos;

public sealed record AuthUserDto(int Id, string Email, string FullName, string Role, string? Department);

public sealed record LoginResponse(string AccessToken, DateTimeOffset ExpiresAtUtc, AuthUserDto User);
