using HelpDesk.Api.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HelpDesk.Api.Data.Configurations;

public sealed class SlaWarningConfiguration : IEntityTypeConfiguration<SlaWarning>
{
    public void Configure(EntityTypeBuilder<SlaWarning> builder)
    {
        builder.ToTable("SlaWarnings");

        // One warning of each kind: a second attempt fails on the key instead of sending twice.
        builder.HasKey(warning => new { warning.RequestId, warning.AssigneeId, warning.Kind, warning.TargetMinutes });

        builder.HasOne(warning => warning.Request).WithMany().HasForeignKey(warning => warning.RequestId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(warning => warning.Assignee).WithMany().HasForeignKey(warning => warning.AssigneeId).OnDelete(DeleteBehavior.Restrict);
    }
}
