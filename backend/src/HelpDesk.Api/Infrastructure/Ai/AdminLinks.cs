using System.Globalization;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Services;

namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>
/// The screens an answer may send the Admin to, and what may narrow each one. A model never writes an address: it picks a screen and
/// values from the lists below, and the code builds the link, so the worst a hostile text can do is point at one of these screens.
/// </summary>
public static class AdminLinks
{
    public const string Dashboard = "dashboard";
    public const string Trends = "trends";
    public const string Requests = "requests";
    public const string Request = "request";
    public const string Users = "users";
    public const string Catalogue = "catalogue";
    public const string Audit = "audit";
    public const string SignIns = "sign-ins";
    public const string Routing = "routing";
    public const string Approvals = "approvals";

    public const int MaxLinks = 4;

    public static readonly IReadOnlyList<string> Screens = [Dashboard, Trends, Requests, Request, Users, Catalogue, Audit, SignIns, Routing, Approvals];

    public static readonly IReadOnlyList<string> Views = ["Open", "Unassigned", "WaitingForApproval", "ApprovalWaitingTooLong", "AtRisk", "Overdue", "Reopened", "ReassignAsked", "RequesterReplied"];

    public static readonly IReadOnlyList<string> Statuses = ["New", "InProgress", "BlockedWaitingForApproval", "Resolved"];

    public static readonly IReadOnlyList<string> Priorities = ["Critical", "High", "Medium", "Low"];

    public static readonly IReadOnlyList<string> Roles = ["Requester", "Assignee", "Admin"];

    public static readonly IReadOnlyList<string> UserStates = ["active", "inactive", "locked"];

    /// <summary>The filters of each screen. A screen that is not listed has none.</summary>
    private static readonly Dictionary<string, string[]> FiltersOf = new(StringComparer.Ordinal)
    {
        [Requests] = ["view", "status", "priority", "assignee", "subCategory", "createdFrom", "createdTo", "search"],
        [Users] = ["role", "status", "search"],
        [Audit] = ["action"],
        [SignIns] = ["result"],
    };

    private static readonly Dictionary<string, string> TitleOf = new(StringComparer.Ordinal)
    {
        [Dashboard] = "Operations Dashboard",
        [Trends] = "Dashboard Trends",
        [Requests] = "All Requests",
        [Request] = "Request",
        [Users] = "Users",
        [Catalogue] = "Sub-categories",
        [Audit] = "Audit log",
        [SignIns] = "Sign-in history",
        [Routing] = "Assignee Routing",
        [Approvals] = "Pending Approvals",
    };

    public static string Title(string screen) => TitleOf.GetValueOrDefault(screen, screen);

    public static IReadOnlyList<string> FilterNames(string screen) => FiltersOf.GetValueOrDefault(screen, []);

    /// <summary>The fixed values a filter takes, or null when it takes free text, a person or a sub-category name.</summary>
    public static IReadOnlyList<string>? ValuesOf(string screen, string filter) => (screen, filter) switch
    {
        (Requests, "view") => Views,
        (Requests, "status") => Statuses,
        (Requests, "priority") => Priorities,
        (Users, "role") => Roles,
        (Users, "status") => UserStates,
        (Audit, "action") => AuditActions.All,
        (SignIns, "result") => SignInHistoryService.Results,
        _ => null,
    };

    /// <summary>
    /// True when the link has a known screen, only filters that screen has, a fixed value for every filter that has a list, and tokens
    /// the model was really given. A request link needs the token of one request; the other screens never have one.
    /// </summary>
    public static bool IsValid(AdminLink link, Func<string, bool> isKnownRequest, Func<string, bool> isKnownPerson, Func<string, bool> isKnownSubCategory)
    {
        if (!Screens.Contains(link.Screen, StringComparer.Ordinal))
        {
            return false;
        }

        if (link.Screen == Request)
        {
            return link.Request is { } token && isKnownRequest(token) && link.Filters.Count == 0;
        }

        if (link.Request is not null)
        {
            return false;
        }

        var allowed = FilterNames(link.Screen);
        foreach (var (name, value) in link.Filters)
        {
            if (!allowed.Contains(name, StringComparer.Ordinal) || string.IsNullOrWhiteSpace(value) || value.Length > 100)
            {
                return false;
            }

            var fixedValues = ValuesOf(link.Screen, name);
            var valid = fixedValues is not null
                ? fixedValues.Contains(value, StringComparer.Ordinal)
                : name switch
                {
                    "assignee" => isKnownPerson(value),
                    "subCategory" => isKnownSubCategory(value),
                    "createdFrom" or "createdTo" => DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
                    // A token in the words to search for becomes the real name or reference, so it has to be one that was given.
                    "search" when value.Contains('[', StringComparison.Ordinal) => isKnownPerson(value) || isKnownRequest(value),
                    _ => true,
                };
            if (!valid)
            {
                return false;
            }
        }

        return true;
    }
}
