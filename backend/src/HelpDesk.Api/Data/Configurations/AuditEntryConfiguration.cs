using HelpDesk.Api.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HelpDesk.Api.Data.Configurations;

public sealed class AuditEntryConfiguration : IEntityTypeConfiguration<AuditEntry>
{
    public void Configure(EntityTypeBuilder<AuditEntry> builder)
    {
        builder.ToTable("AuditEntries");

        builder.HasKey(entry => entry.Id);
        builder.Property(entry => entry.Action).HasMaxLength(50).IsRequired();
        builder.Property(entry => entry.SubjectType).HasMaxLength(30);
        builder.Property(entry => entry.Detail).HasMaxLength(500);

        builder.HasOne(entry => entry.Actor).WithMany().HasForeignKey(entry => entry.ActorId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(entry => entry.TargetUser).WithMany().HasForeignKey(entry => entry.TargetUserId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(entry => new { entry.TargetUserId, entry.CreatedAt, entry.Id }).HasDatabaseName("IX_AuditEntries_Target");
        builder.HasIndex(entry => new { entry.SubjectType, entry.CreatedAt, entry.Id }).HasDatabaseName("IX_AuditEntries_Subject");
    }
}
