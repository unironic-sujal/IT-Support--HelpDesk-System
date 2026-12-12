namespace HelpDesk.Api.Services.Attachments;

/// <summary>
/// Decides what a file really is from its first bytes, not from its name or the type the browser claimed (US-12.1 AC3).
/// A file is accepted only when its contents match the type its extension says.
/// </summary>
public static class FileSignatures
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF];
    private static readonly byte[] Pdf = "%PDF-"u8.ToArray();

    /// <summary>The content type when the bytes match the extension; null when they do not or the extension is not one we handle.</summary>
    public static string? Detect(ReadOnlySpan<byte> content, string extension) => extension.ToLowerInvariant() switch
    {
        "png" when content.StartsWith(Png) => "image/png",
        "jpg" or "jpeg" when content.StartsWith(Jpeg) => "image/jpeg",
        "pdf" when StartsWithPdf(content) => "application/pdf",
        "txt" or "log" when LooksLikeText(content) => "text/plain",
        _ => null,
    };

    // Some tools put a few bytes in front of the header; the standard allows up to 1024.
    private static bool StartsWithPdf(ReadOnlySpan<byte> content) => content[..Math.Min(content.Length, 1024)].IndexOf(Pdf) >= 0;

    /// <summary>Text has no NUL bytes and no control characters other than tab, line breaks, form feed and escape (ANSI colours in logs). UTF-16 with a byte order mark is text too.</summary>
    private static bool LooksLikeText(ReadOnlySpan<byte> content)
    {
        if (content.Length >= 2 && ((content[0] == 0xFF && content[1] == 0xFE) || (content[0] == 0xFE && content[1] == 0xFF)))
        {
            return content.Length % 2 == 0;
        }

        foreach (var value in content)
        {
            if (value == 0 || (value < 0x20 && value is not (0x09 or 0x0A or 0x0C or 0x0D or 0x1B)))
            {
                return false;
            }
        }

        return true;
    }
}
