namespace HelpDesk.Api.Domain.Entities;

public class AppSetting
{
    public string Key { get; set; } = string.Empty;

    public string Value { get; set; } = string.Empty;

    /// <summary>int, bool or string.</summary>
    public string ValueType { get; set; } = "string";

    public string Description { get; set; } = string.Empty;

    public DateTimeOffset UpdatedAt { get; set; }
}
