using HelpDesk.Api.Domain.Enums;

namespace HelpDesk.Api.Domain.Entities;

public class SubCategory
{
    public int Id { get; set; }

    public int CategoryId { get; set; }

    public Category? Category { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public Priority DefaultPriority { get; set; }

    /// <summary>The least urgent priority allowed for this sub-category.</summary>
    public Priority MinimumPriority { get; set; }

    public bool RequiresApproval { get; set; }

    public FieldRule AssetTagRule { get; set; }

    public FieldRule DeviceTypeRule { get; set; }

    public bool RequiresTargetSystem { get; set; }

    public bool RequiresVpnDetails { get; set; }

    /// <summary>Requests of this sub-category are outages: they show on the Admin Dashboard until resolved (US-14.6).</summary>
    public bool IsOutage { get; set; }

    public bool IsActive { get; set; } = true;

    public int SortOrder { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }
}
