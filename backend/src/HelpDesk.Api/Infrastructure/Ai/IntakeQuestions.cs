namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>The names of the details a request may need. They are also what the screen gets in its list of what is missing.</summary>
public static class IntakeFields
{
    public const string SubCategory = "subCategory";
    public const string Title = "title";
    public const string Description = "description";
    public const string AssetTag = "assetTag";
    public const string DeviceType = "deviceType";
    public const string TargetSystem = "targetSystem";
    public const string VpnStartDate = "vpnStartDate";
    public const string VpnDurationMonths = "vpnDurationMonths";
    public const string VpnReason = "vpnReason";
}

/// <summary>
/// The questions the assistant asks in its own words (the rule-based interviewer always, and the model's replies when a
/// model answer cannot be used). The opening phrase of each question is how the next turn knows what the person just
/// answered, and how often it was already asked.
/// </summary>
public static class IntakeQuestions
{
    private static readonly (string Field, string Lead)[] Leads =
    [
        (IntakeFields.SubCategory, "Tell me what is going wrong"),
        (IntakeFields.SubCategory, "Can you tell me a bit more about what is not working"),
        (IntakeFields.Description, "Can you add a little more detail"),
        (IntakeFields.AssetTag, "What is the asset tag"),
        (IntakeFields.DeviceType, "What kind of device is it"),
        (IntakeFields.TargetSystem, "Which system or application is this for"),
        (IntakeFields.VpnStartDate, "On what date should the access start"),
        (IntakeFields.VpnDurationMonths, "For how many months do you need it"),
        (IntakeFields.VpnReason, "What will you work on, and why do you need the VPN"),
    ];

    /// <summary>How many times the person may be asked the same thing before the assistant stops asking and hands over to the form.</summary>
    public const int MaximumAsks = 2;

    public static string Ask(string field, DateOnly today, bool hasProblemText) => field switch
    {
        IntakeFields.SubCategory => hasProblemText
            ? "Can you tell me a bit more about what is not working, or what you need?"
            : "Tell me what is going wrong, or what you need, in a sentence or two.",
        IntakeFields.Title or IntakeFields.Description => "Can you add a little more detail, such as what you see or when it started?",
        IntakeFields.AssetTag => "What is the asset tag on the device? It is on a sticker, for example LT-4521.",
        IntakeFields.DeviceType => "What kind of device is it: laptop, desktop, monitor, printer, mobile or other?",
        IntakeFields.TargetSystem => "Which system or application is this for?",
        IntakeFields.VpnStartDate => $"On what date should the access start? It can be today or later, for example {today.AddDays(7):yyyy-MM-dd}.",
        IntakeFields.VpnDurationMonths => "For how many months do you need it: 1, 2 or 3?",
        IntakeFields.VpnReason => "What will you work on, and why do you need the VPN?",
        _ => "Can you tell me more?",
    };

    public static string Label(string field) => field switch
    {
        IntakeFields.SubCategory => "What this is about",
        IntakeFields.Title => "A short title",
        IntakeFields.Description => "A description of the problem",
        IntakeFields.AssetTag => "Asset tag",
        IntakeFields.DeviceType => "Device type",
        IntakeFields.TargetSystem => "System or application",
        IntakeFields.VpnStartDate => "Start date (today or later)",
        IntakeFields.VpnDurationMonths => "Months of access (1 to 3)",
        IntakeFields.VpnReason => "Reason (at least 10 characters)",
        _ => field,
    };

    /// <summary>Which detail a message from the assistant asked for, or null when it was not one of the assistant's own questions.</summary>
    public static string? Detect(string? assistantText)
    {
        if (string.IsNullOrEmpty(assistantText))
        {
            return null;
        }

        foreach (var (field, lead) in Leads)
        {
            if (assistantText.Contains(lead, StringComparison.OrdinalIgnoreCase))
            {
                return field;
            }
        }

        return null;
    }

    /// <summary>How many of the assistant's messages asked for this detail.</summary>
    public static int TimesAsked(IEnumerable<string> assistantTexts, string field)
    {
        var detail = field == IntakeFields.Title ? IntakeFields.Description : field;
        return assistantTexts.Count(text => Detect(text) == detail);
    }
}
