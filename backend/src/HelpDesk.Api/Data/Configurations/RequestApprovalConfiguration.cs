using HelpDesk.Api.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HelpDesk.Api.Data.Configurations;

public sealed class RequestApprovalConfiguration : IEntityTypeConfiguration<RequestApproval>
{
    public void Configure(EntityTypeBuilder<RequestApproval> builder)
    {
        builder.ToTable("RequestApprovals", table =>
        {
            table.HasCheckConstraint("CK_RequestApprovals_Kind", "[Kind] BETWEEN 1 AND 2");
            table.HasCheckConstraint("CK_RequestApprovals_ApproverType", "[ApproverType] BETWEEN 1 AND 3");
            table.HasCheckConstraint("CK_RequestApprovals_Decision", "[Decision] BETWEEN 0 AND 2");
            table.HasCheckConstraint("CK_RequestApprovals_DecidedAt", "([Decision] = 0 AND [DecidedAt] IS NULL) OR ([Decision] <> 0 AND [DecidedAt] IS NOT NULL)");
            table.HasCheckConstraint("CK_RequestApprovals_RejectionReason", "[Decision] <> 2 OR [DecisionReason] IS NOT NULL");
            table.HasCheckConstraint("CK_RequestApprovals_RequestNote", "[RequestNote] IS NULL OR [Kind] = 2");
        });

        builder.HasKey(approval => approval.Id);
        builder.Property(approval => approval.DecisionReason).HasMaxLength(1000);
        builder.Property(approval => approval.AiSummary).HasMaxLength(500);
        builder.Property(approval => approval.RequestNote).HasMaxLength(2000);
        builder.Property(approval => approval.RowVersion).IsRowVersion();

        builder.HasOne(approval => approval.Request).WithMany().HasForeignKey(approval => approval.RequestId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(approval => approval.Approver).WithMany().HasForeignKey(approval => approval.ApproverId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(approval => approval.RequestedBy).WithMany().HasForeignKey(approval => approval.RequestedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(approval => approval.DecidedBy).WithMany().HasForeignKey(approval => approval.DecidedById).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(approval => approval.RequestId)
            .IsUnique()
            .HasFilter("[Decision] = 0")
            .HasDatabaseName("UX_RequestApprovals_OnePending");
        builder.HasIndex(approval => new { approval.ApproverId, approval.Decision })
            .HasDatabaseName("IX_RequestApprovals_Approver");
        builder.HasIndex(approval => approval.RequestedAt)
            .IncludeProperties(approval => new { approval.ReminderSentAt, approval.ApproverId })
            .HasFilter("[Decision] = 0")
            .HasDatabaseName("IX_RequestApprovals_Reminder");
    }
}
