namespace HelpDesk.Api.Dtos;

/// <summary>A new password chosen with the token from an emailed link.</summary>
public sealed record ResetPasswordRequest(string Token, string NewPassword);
