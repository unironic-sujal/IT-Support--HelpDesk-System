using HelpDesk.Api.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HelpDesk.Api.Data.Configurations;

public sealed class RequestCommentConfiguration : IEntityTypeConfiguration<RequestComment>
{
    public void Configure(EntityTypeBuilder<RequestComment> builder)
    {
        builder.ToTable("RequestComments");

        builder.HasKey(comment => comment.Id);
        builder.Property(comment => comment.Body).HasMaxLength(2000).IsRequired();
        builder.Property(comment => comment.IsInternal).HasDefaultValue(false);

        builder.HasOne(comment => comment.Request).WithMany().HasForeignKey(comment => comment.RequestId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(comment => comment.Author).WithMany().HasForeignKey(comment => comment.AuthorId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(comment => new { comment.RequestId, comment.CreatedAt, comment.Id })
            .HasDatabaseName("IX_RequestComments_Request");
    }
}
