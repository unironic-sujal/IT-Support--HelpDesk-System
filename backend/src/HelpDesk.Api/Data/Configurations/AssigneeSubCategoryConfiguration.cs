using HelpDesk.Api.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HelpDesk.Api.Data.Configurations;

public sealed class AssigneeSubCategoryConfiguration : IEntityTypeConfiguration<AssigneeSubCategory>
{
    public void Configure(EntityTypeBuilder<AssigneeSubCategory> builder)
    {
        builder.ToTable("AssigneeSubCategories");
        builder.HasKey(link => new { link.AssigneeId, link.SubCategoryId });

        builder.HasOne(link => link.Assignee)
            .WithMany()
            .HasForeignKey(link => link.AssigneeId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(link => link.SubCategory)
            .WithMany()
            .HasForeignKey(link => link.SubCategoryId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(link => new { link.SubCategoryId, link.AssigneeId })
            .HasDatabaseName("IX_AssigneeSubCategories_SubCategory");
    }
}
