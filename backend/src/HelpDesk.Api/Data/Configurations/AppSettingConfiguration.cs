using HelpDesk.Api.Data.Seed;
using HelpDesk.Api.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HelpDesk.Api.Data.Configurations;

public sealed class AppSettingConfiguration : IEntityTypeConfiguration<AppSetting>
{
    public void Configure(EntityTypeBuilder<AppSetting> builder)
    {
        builder.ToTable("AppSettings", table =>
            table.HasCheckConstraint("CK_AppSettings_ValueType", "[ValueType] IN ('int', 'bool', 'string')"));

        builder.HasKey(setting => setting.Key);
        builder.Property(setting => setting.Key).HasMaxLength(100);
        builder.Property(setting => setting.Value).HasMaxLength(500).IsRequired();
        builder.Property(setting => setting.ValueType).HasMaxLength(10).IsRequired();
        builder.Property(setting => setting.Description).HasMaxLength(300).IsRequired();

        builder.HasData(SeedData.Settings);
    }
}
