namespace HelpDesk.Api.Dtos;

/// <summary>The VPN reason a Requester wants checked, and the sub-category it is for (US-11.3).</summary>
public sealed record CheckReasonDto(string Reason, int SubCategoryId);

/// <summary>
/// The answer to a reason check. Available is false when the AI could not answer (AC3), and then no result is shown.
/// The result is advice only and is always labelled as an AI suggestion (US-11.1 AC8).
/// </summary>
public sealed record ReasonCheckDto(bool Available, bool? IsClear, string? Tip, string Label);
