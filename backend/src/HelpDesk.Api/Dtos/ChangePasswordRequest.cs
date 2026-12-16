namespace HelpDesk.Api.Dtos;

/// <summary>A person choosing their own password. The current one is asked for again, so a left-open screen cannot be used to take the account.</summary>
public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);
