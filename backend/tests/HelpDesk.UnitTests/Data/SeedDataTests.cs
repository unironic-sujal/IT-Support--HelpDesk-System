using HelpDesk.Api.Data.Seed;
using HelpDesk.Api.Domain.Enums;
using Xunit;

namespace HelpDesk.UnitTests.Data;

public class SeedDataTests
{
    [Fact]
    public void Nine_sub_categories_with_unique_ids_and_names_are_seeded()
    {
        Assert.Equal(9, SeedData.SubCategories.Length);
        Assert.Equal(9, SeedData.SubCategories.Select(s => s.Id).Distinct().Count());
        Assert.Equal(9, SeedData.SubCategories.Select(s => s.Name).Distinct().Count());
    }

    [Fact]
    public void Every_default_priority_is_at_least_as_urgent_as_the_minimum()
    {
        Assert.All(SeedData.SubCategories, s => Assert.True(s.DefaultPriority <= s.MinimumPriority, s.Name));
    }

    [Fact]
    public void Outage_is_High_and_cannot_be_lowered()
    {
        var outage = SeedData.SubCategories.Single(s => s.Name == "Server / Network Outage");

        Assert.Equal(Priority.High, outage.DefaultPriority);
        Assert.Equal(Priority.High, outage.MinimumPriority);
    }

    [Fact]
    public void Only_Account_Access_and_VPN_Access_require_approval()
    {
        var names = SeedData.SubCategories.Where(s => s.RequiresApproval).Select(s => s.Name).OrderBy(n => n).ToArray();

        Assert.Equal(new[] { "Account & Access", "VPN Access" }, names);
    }

    [Fact]
    public void Seed_timestamp_is_the_fixed_utc_value()
    {
        var expected = new DateTimeOffset(2026, 11, 25, 0, 0, 0, TimeSpan.Zero);

        Assert.Equal(expected, SeedData.Timestamp);
        Assert.All(SeedData.SubCategories, s => Assert.Equal(expected, s.CreatedAt));
        Assert.All(SeedData.Settings, s => Assert.Equal(expected, s.UpdatedAt));
    }

    [Fact]
    public void Setting_keys_are_unique_and_sla_targets_match_the_spec()
    {
        var settings = SeedData.Settings.ToDictionary(s => s.Key, s => s.Value);

        Assert.Equal(SeedData.Settings.Length, settings.Count);
        Assert.Equal("240", settings["Sla.Critical.Minutes"]);
        Assert.Equal("480", settings["Sla.High.Minutes"]);
        Assert.Equal("1440", settings["Sla.Medium.Minutes"]);
        Assert.Equal("4320", settings["Sla.Low.Minutes"]);
        Assert.Equal("80", settings["Sla.AtRiskPercent"]);
    }
}
