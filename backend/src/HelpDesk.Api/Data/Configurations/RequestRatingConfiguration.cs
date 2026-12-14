using HelpDesk.Api.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HelpDesk.Api.Data.Configurations;

public sealed class RequestRatingConfiguration : IEntityTypeConfiguration<RequestRating>
{
    public void Configure(EntityTypeBuilder<RequestRating> builder)
    {
        builder.ToTable("RequestRatings", table => table.HasCheckConstraint("CK_RequestRatings_Score", "[Score] BETWEEN 1 AND 5"));

        // One rating per request, so the request id is the key.
        builder.HasKey(rating => rating.RequestId);
        builder.Property(rating => rating.Comment).HasMaxLength(500);

        builder.HasOne(rating => rating.Request).WithOne().HasForeignKey<RequestRating>(rating => rating.RequestId).OnDelete(DeleteBehavior.Cascade);

        // The dashboard averages the ratings of the last days.
        builder.HasIndex(rating => rating.RatedAt).HasDatabaseName("IX_RequestRatings_RatedAt");
    }
}
