namespace HelpDesk.Api.Domain.Enums;

/// <summary>Stored as tinyint. A smaller number is more urgent.</summary>
public enum Priority : byte
{
    Critical = 1,
    High = 2,
    Medium = 3,
    Low = 4,
}
