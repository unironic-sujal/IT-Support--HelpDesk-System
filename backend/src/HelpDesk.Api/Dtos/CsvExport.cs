namespace HelpDesk.Api.Dtos;

/// <summary>A CSV file, how many lines it holds and whether more lines matched than it may hold.</summary>
public sealed record CsvExport(byte[] Content, string FileName, int RowCount, bool Truncated);
