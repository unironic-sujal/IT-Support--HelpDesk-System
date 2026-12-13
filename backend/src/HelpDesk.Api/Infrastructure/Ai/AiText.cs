using System.Globalization;
using System.Text;

namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>Cleans text before it reaches any provider, so hidden characters cannot carry instructions (US-11.1 AC6, AC7).</summary>
public static class AiText
{
    public const int MaxInputLength = 1000;

    /// <summary>
    /// Replaces control characters with spaces, drops invisible format characters (zero-width and bidirectional marks),
    /// collapses runs of blanks, keeps single line breaks and caps the length.
    /// </summary>
    public static string Clean(string? value, int maxLength = MaxInputLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(Math.Min(value.Length, maxLength));
        var lastWasBlank = true;
        foreach (var character in value)
        {
            var category = char.GetUnicodeCategory(character);
            if (category == UnicodeCategory.Format)
            {
                continue;
            }

            if (character is '\n' or '\r')
            {
                if (builder.Length > 0 && builder[^1] == ' ')
                {
                    builder.Length--;
                }

                if (builder.Length > 0 && builder[^1] != '\n')
                {
                    builder.Append('\n');
                }

                lastWasBlank = true;
                continue;
            }

            if (char.IsControl(character) || char.IsWhiteSpace(character) || category == UnicodeCategory.LineSeparator || category == UnicodeCategory.ParagraphSeparator)
            {
                if (!lastWasBlank)
                {
                    builder.Append(' ');
                    lastWasBlank = true;
                }

                continue;
            }

            builder.Append(character);
            lastWasBlank = false;
        }

        var cleaned = builder.ToString().Trim();
        return cleaned.Length > maxLength ? cleaned[..maxLength].TrimEnd() : cleaned;
    }
}
