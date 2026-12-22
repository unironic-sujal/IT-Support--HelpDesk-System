namespace HelpDesk.Api.Services.Attachments;

/// <summary>Turns the name a browser sent into a safe name to show: no folders, no control or path characters (US-12.1 AC5).</summary>
public static class FileNameCleaner
{
    private const int MaxLength = 255;
    private static readonly char[] Forbidden = ['<', '>', ':', '"', '|', '?', '*', '/', '\\'];

    public static string Clean(string? name)
    {
        var value = name ?? string.Empty;

        // Take what follows the last slash of either kind, so "../../x.txt" and "C:\dir\x.txt" both become "x.txt".
        var lastSeparator = value.LastIndexOfAny(['/', '\\']);
        if (lastSeparator >= 0)
        {
            value = value[(lastSeparator + 1)..];
        }

        var cleaned = new string(value.Where(character => !char.IsControl(character) && Array.IndexOf(Forbidden, character) < 0).ToArray()).Trim().Trim('.', ' ');
        if (cleaned.Length == 0)
        {
            return "file";
        }

        if (cleaned.Length <= MaxLength)
        {
            return cleaned;
        }

        return Shorten(cleaned, MaxLength);
    }

    /// <summary>The name cut to fit a column, keeping the extension so it still says what kind of file it was.</summary>
    public static string Shorten(string name, int maxLength)
    {
        if (name.Length <= maxLength)
        {
            return name;
        }

        var extension = Path.GetExtension(name);
        return extension.Length >= maxLength ? name[..maxLength] : name[..(maxLength - extension.Length)] + extension;
    }
}
