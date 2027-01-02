namespace HelpDesk.Api.Infrastructure.Auth;

/// <summary>Where a sign-in came from: the address of the caller (behind the trusted proxies) and the browser in a few words.</summary>
public sealed record SignInClient(string? IpAddress, string Device)
{
    public static SignInClient From(HttpContext context)
    {
        var address = context.Connection.RemoteIpAddress;
        if (address is { IsIPv4MappedToIPv6: true })
        {
            address = address.MapToIPv4();
        }

        return new SignInClient(address?.ToString(), DeviceName.From(context.Request.Headers.UserAgent));
    }
}

/// <summary>
/// Turns the User-Agent header into words such as <c>Chrome on Windows</c>. The caller writes that header and can put anything in it, so
/// only words from the lists below are ever kept, never the header itself.
/// </summary>
public static class DeviceName
{
    public const string Unknown = "Unknown";
    public const string NotABrowser = "Not a browser";

    /// <summary>The order matters: nearly every browser also calls itself Chrome or Safari.</summary>
    private static readonly (string Mark, string Name)[] Browsers =
    [
        ("Edg/", "Edge"),
        ("EdgA/", "Edge"),
        ("EdgiOS/", "Edge"),
        ("OPR/", "Opera"),
        ("SamsungBrowser/", "Samsung Internet"),
        ("Firefox/", "Firefox"),
        ("FxiOS/", "Firefox"),
        ("CriOS/", "Chrome"),
        ("Chrome/", "Chrome"),
        ("Safari/", "Safari"),
    ];

    /// <summary>Android also calls itself Linux, and an iPhone also says Mac OS X.</summary>
    private static readonly (string Mark, string Name)[] Systems =
    [
        ("iPhone", "iPhone"),
        ("iPad", "iPad"),
        ("Android", "Android"),
        ("Windows", "Windows"),
        ("CrOS", "ChromeOS"),
        ("Mac OS X", "macOS"),
        ("Linux", "Linux"),
    ];

    public static string From(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent))
        {
            return Unknown;
        }

        var browser = Find(Browsers, userAgent);
        if (browser is null)
        {
            return NotABrowser;
        }

        var system = Find(Systems, userAgent);
        return system is null ? browser : $"{browser} on {system}";
    }

    private static string? Find((string Mark, string Name)[] marks, string userAgent) =>
        marks.FirstOrDefault(item => userAgent.Contains(item.Mark, StringComparison.Ordinal)).Name;
}
