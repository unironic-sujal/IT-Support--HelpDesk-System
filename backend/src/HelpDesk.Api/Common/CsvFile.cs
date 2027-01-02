using System.Globalization;
using System.Text;

namespace HelpDesk.Api.Common;

/// <summary>Builds a CSV file that opens safely in a spreadsheet.</summary>
public static class CsvFile
{
    private static readonly char[] FormulaStarts = ['=', '+', '-', '@', '\t', '\r'];

    public static byte[] Build(string header, IEnumerable<string?[]> rows)
    {
        var csv = new StringBuilder();
        csv.Append(header).Append("\r\n");
        foreach (var row in rows)
        {
            csv.AppendJoin(',', row.Select(Cell)).Append("\r\n");
        }

        // A byte order mark makes Excel read the file as UTF-8.
        return [.. new UTF8Encoding(true).GetPreamble(), .. Encoding.UTF8.GetBytes(csv.ToString())];
    }

    public static string Time(DateTimeOffset value) => value.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    /// <summary>
    /// Quotes a cell. A cell that starts like a formula gets a leading apostrophe, so a spreadsheet shows the text instead of running it
    /// (people can type such text into a name, a description or the sign-in page).
    /// </summary>
    private static string Cell(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var text = value.IndexOfAny(FormulaStarts) == 0 ? "'" + value : value;
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }
}
