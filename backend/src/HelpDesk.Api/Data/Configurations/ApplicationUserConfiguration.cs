using HelpDesk.Api.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HelpDesk.Api.Data.Configurations;

public sealed class ApplicationUserConfiguration : IEntityTypeConfiguration<ApplicationUser>
{
    public void Configure(EntityTypeBuilder<ApplicationUser> builder)
    {
        builder.ToTable("AspNetUsers", table =>
            table.HasCheckConstraint("CK_Users_ManagerNotSelf", "[ReportingManagerId] IS NULL OR [ReportingManagerId] <> [Id]"));

        builder.Property(user => user.FullName).HasMaxLength(100).IsRequired();
        builder.Property(user => user.Department).HasMaxLength(100);
        builder.Property(user => user.MustChangePassword).HasDefaultValue(false);

        builder.HasOne(user => user.ReportingManager)
            .WithMany()
            .HasForeignKey(user => user.ReportingManagerId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(user => user.ReportingManagerId).HasDatabaseName("IX_Users_ReportingManagerId");
        builder.HasIndex(user => new { user.IsActive, user.IsAvailable })
            .HasDatabaseName("IX_Users_Active_Available")
            .IncludeProperties(user => user.LastAssignedAt);
        builder.HasIndex(user => user.NormalizedEmail)
            .HasDatabaseName("UX_Users_NormalizedEmail")
            .IsUnique()
            .HasFilter("[NormalizedEmail] IS NOT NULL");
    }
}
