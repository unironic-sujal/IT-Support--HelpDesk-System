using HelpDesk.Api.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HelpDesk.Api.Data.Configurations;

public sealed class RequestHistoryConfiguration : IEntityTypeConfiguration<RequestHistory>
{
    public void Configure(EntityTypeBuilder<RequestHistory> builder)
    {
        builder.ToTable("RequestHistory", table =>
            table.HasCheckConstraint("CK_RequestHistory_EventType", "[EventType] BETWEEN 1 AND 10"));

        builder.HasKey(history => history.Id);
        builder.Property(history => history.OldValue).HasMaxLength(100);
        builder.Property(history => history.NewValue).HasMaxLength(100);
        builder.Property(history => history.Reason).HasMaxLength(1000);

        builder.HasOne(history => history.Request).WithMany().HasForeignKey(history => history.RequestId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(history => history.ActorUser).WithMany().HasForeignKey(history => history.ActorUserId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(history => new { history.RequestId, history.CreatedAt, history.Id })
            .HasDatabaseName("IX_RequestHistory_Request");
    }
}
