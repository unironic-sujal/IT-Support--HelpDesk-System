using HelpDesk.Api.Domain.Enums;

namespace HelpDesk.Api.Dtos;

/// <summary>Filters and paging of the Admin's sign-in history.</summary>
public sealed class SignInHistoryQuery
{
    public int Page { get; set; } = 1;

    public int PageSize { get; set; } = 25;

    /// <summary><c>Failed</c> for every refused sign-in, or one outcome such as <c>WrongPassword</c>. Empty means all.</summary>
    public string? Result { get; set; }

    /// <summary>First day to include, in UTC.</summary>
    public DateOnly? From { get; set; }

    /// <summary>Last day to include, in UTC.</summary>
    public DateOnly? To { get; set; }

    /// <summary>Looks in the name of the person, the address that was typed and the IP address.</summary>
    public string? Search { get; set; }
}

/// <summary>One attempt to sign in. <c>UserName</c> is empty when no account has the address.</summary>
public sealed record SignInEventDto(
    long Id,
    SignInOutcome Outcome,
    string? UserName,
    string Email,
    string? IpAddress,
    string Device,
    DateTimeOffset CreatedAt);
