using HelpDesk.Api.Data.Seed;
using HelpDesk.Api.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HelpDesk.Api.Data.Configurations;

public sealed class SubCategoryConfiguration : IEntityTypeConfiguration<SubCategory>
{
    public void Configure(EntityTypeBuilder<SubCategory> builder)
    {
        builder.ToTable("SubCategories", table =>
        {
            table.HasCheckConstraint("CK_SubCategories_DefaultPriority", "[DefaultPriority] BETWEEN 1 AND 4");
            table.HasCheckConstraint("CK_SubCategories_MinimumPriority", "[MinimumPriority] BETWEEN 1 AND 4");
            table.HasCheckConstraint("CK_SubCategories_DefaultVsMinimum", "[DefaultPriority] <= [MinimumPriority]");
            table.HasCheckConstraint("CK_SubCategories_AssetTagRule", "[AssetTagRule] BETWEEN 0 AND 2");
            table.HasCheckConstraint("CK_SubCategories_DeviceTypeRule", "[DeviceTypeRule] BETWEEN 0 AND 2");
        });

        builder.HasKey(subCategory => subCategory.Id);
        builder.Property(subCategory => subCategory.Name).HasMaxLength(100).IsRequired();
        builder.Property(subCategory => subCategory.Description).HasMaxLength(500).IsRequired();

        builder.HasOne(subCategory => subCategory.Category)
            .WithMany(category => category.SubCategories)
            .HasForeignKey(subCategory => subCategory.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(subCategory => new { subCategory.CategoryId, subCategory.Name })
            .HasDatabaseName("UX_SubCategories_Category_Name")
            .IsUnique();
        builder.HasIndex(subCategory => new { subCategory.IsActive, subCategory.SortOrder })
            .HasDatabaseName("IX_SubCategories_Active");

        builder.HasData(SeedData.SubCategories);
    }
}
