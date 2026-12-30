using HelpDesk.Api.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HelpDesk.Api.Data.Configurations;

public sealed class ReassignAskConfiguration : IEntityTypeConfiguration<ReassignAsk>
{
    public void Configure(EntityTypeBuilder<ReassignAsk> builder)
    {
        builder.ToTable("ReassignAsks", table =>
        {
            table.HasCheckConstraint("CK_ReassignAsks_Outcome", "[Outcome] BETWEEN 0 AND 4");
            table.HasCheckConstraint("CK_ReassignAsks_Closed", "([Outcome] = 0 AND [ClosedAt] IS NULL AND [ClosedById] IS NULL) OR ([Outcome] <> 0 AND [ClosedAt] IS NOT NULL AND [ClosedById] IS NOT NULL)");
        });

        builder.HasKey(ask => ask.Id);
        builder.Property(ask => ask.Reason).HasMaxLength(1000).IsRequired();

        builder.HasOne(ask => ask.Request).WithMany().HasForeignKey(ask => ask.RequestId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(ask => ask.AskedBy).WithMany().HasForeignKey(ask => ask.AskedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(ask => ask.ClosedBy).WithMany().HasForeignKey(ask => ask.ClosedById).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(ask => ask.RequestId)
            .IsUnique()
            .HasFilter("[Outcome] = 0")
            .HasDatabaseName("UX_ReassignAsks_OnePending");
    }
}
