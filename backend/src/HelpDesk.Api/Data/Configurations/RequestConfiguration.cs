using HelpDesk.Api.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HelpDesk.Api.Data.Configurations;

public sealed class RequestConfiguration : IEntityTypeConfiguration<Request>
{
    public void Configure(EntityTypeBuilder<Request> builder)
    {
        builder.ToTable("Requests", table =>
        {
            table.HasCheckConstraint("CK_Requests_Priority", "[Priority] BETWEEN 1 AND 4");
            table.HasCheckConstraint("CK_Requests_Status", "[Status] BETWEEN 1 AND 4");
            table.HasCheckConstraint("CK_Requests_HoldReason", "([Status] = 3 AND [HoldReason] IN (1, 2, 3)) OR ([Status] <> 3 AND [HoldReason] IS NULL)");
            table.HasCheckConstraint("CK_Requests_ResolutionType", "([Status] = 4 AND [ResolutionType] IN (1, 2)) OR ([Status] <> 4 AND [ResolutionType] IS NULL)");
            table.HasCheckConstraint("CK_Requests_ResolvedAt", "([Status] = 4 AND [ResolvedAt] IS NOT NULL) OR ([Status] <> 4 AND [ResolvedAt] IS NULL)");
            table.HasCheckConstraint("CK_Requests_DeviceType", "[DeviceType] IS NULL OR [DeviceType] BETWEEN 1 AND 6");
            table.HasCheckConstraint("CK_Requests_VpnDuration", "[VpnDurationMonths] IS NULL OR [VpnDurationMonths] BETWEEN 1 AND 3");
            table.HasCheckConstraint("CK_Requests_VpnFields", "([VpnStartDate] IS NULL AND [VpnDurationMonths] IS NULL AND [VpnReason] IS NULL) OR ([VpnStartDate] IS NOT NULL AND [VpnDurationMonths] IS NOT NULL AND [VpnReason] IS NOT NULL)");
        });

        builder.HasKey(request => request.Id);

        builder.Property(request => request.RequestNumber)
            .HasDefaultValueSql("NEXT VALUE FOR dbo.RequestNumberSeq")
            .ValueGeneratedOnAdd();
        builder.Property(request => request.Reference)
            .HasMaxLength(9)
            .HasComputedColumnSql("'IT-' + RIGHT('00000' + CONVERT(varchar(10), [RequestNumber]), 6)", stored: true);

        builder.Property(request => request.Title).HasMaxLength(150).IsRequired();
        builder.Property(request => request.Description).HasMaxLength(2000).IsRequired();
        builder.Property(request => request.AssetTag).HasMaxLength(20);
        builder.Property(request => request.TargetSystem).HasMaxLength(100);
        builder.Property(request => request.VpnReason).HasMaxLength(500);
        builder.Property(request => request.RowVersion).IsRowVersion();

        builder.HasOne(request => request.SubCategory).WithMany().HasForeignKey(request => request.SubCategoryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(request => request.Requester).WithMany().HasForeignKey(request => request.RequesterId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(request => request.Assignee).WithMany().HasForeignKey(request => request.AssigneeId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(request => request.RequestNumber).IsUnique().HasDatabaseName("UX_Requests_RequestNumber");
        builder.HasIndex(request => request.Reference).IsUnique().HasDatabaseName("UX_Requests_Reference");
        builder.HasIndex(request => new { request.RequesterId, request.CreatedAt })
            .IsDescending(false, true)
            .HasDatabaseName("IX_Requests_Requester_Created");
        builder.HasIndex(request => new { request.AssigneeId, request.Status })
            .IncludeProperties(request => new { request.Priority, request.SlaDueAt })
            .HasDatabaseName("IX_Requests_Assignee_Status");
        builder.HasIndex(request => new { request.Status, request.Priority, request.CreatedAt })
            .IsDescending(false, false, true)
            .HasDatabaseName("IX_Requests_Status_Priority");
        builder.HasIndex(request => new { request.SubCategoryId, request.CreatedAt })
            .IsDescending(false, true)
            .HasDatabaseName("IX_Requests_SubCategory_Created");
        builder.HasIndex(request => request.CreatedAt)
            .HasFilter("[Status] = 1 AND [AssigneeId] IS NULL")
            .HasDatabaseName("IX_Requests_Unassigned");
        builder.HasIndex(request => request.SlaDueAt)
            .HasFilter("[SlaDueAt] IS NOT NULL")
            .HasDatabaseName("IX_Requests_SlaDue");
        builder.HasIndex(request => request.CreatedAt)
            .HasDatabaseName("IX_Requests_Created");
        builder.HasIndex(request => request.ResolvedAt)
            .HasFilter("[ResolvedAt] IS NOT NULL")
            .HasDatabaseName("IX_Requests_Resolved");
        builder.HasIndex(request => request.VpnExpiryDate)
            .HasFilter("[VpnExpiryDate] IS NOT NULL")
            .HasDatabaseName("IX_Requests_VpnExpiry");
    }
}
