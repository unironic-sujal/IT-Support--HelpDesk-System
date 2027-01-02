namespace HelpDesk.Api.Domain.Enums;

/// <summary>How one attempt to sign in ended. Only an Admin ever sees it: the person who tries gets the same answer to every refusal.</summary>
public enum SignInOutcome
{
    SignedIn = 1,

    WrongPassword = 2,

    /// <summary>The wrong password that locked the account.</summary>
    AccountLocked = 3,

    /// <summary>Refused because the account was locked already, whatever the password was.</summary>
    RefusedWhileLocked = 4,

    UnknownAccount = 5,

    InactiveAccount = 6,
}
