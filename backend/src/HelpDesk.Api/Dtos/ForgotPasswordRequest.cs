namespace HelpDesk.Api.Dtos;

/// <summary>Someone who cannot sign in asks for a link to choose a new password. The answer is the same whether or not the address has an account.</summary>
public sealed record ForgotPasswordRequest(string Email);
