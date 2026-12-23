using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HelpDesk.Api.Data.Configurations;

public sealed class RequestCommentConfiguration : IEntityTypeConfiguration<RequestComment>
{
    public void Configure(EntityTypeBuilder<RequestComment> builder)
    {
        builder.ToTable("RequestComments", table =>
        {
            table.HasCheckConstraint("CK_RequestComments_Kind", "[Kind] BETWEEN 0 AND 3");
            table.HasCheckConstraint("CK_RequestComments_HoldReason", "([Kind] = 1 AND [HoldReason] IN (1, 2, 3)) OR ([Kind] <> 1 AND [HoldReason] IS NULL)");
            table.HasCheckConstraint("CK_RequestComments_NoteIsReply", "[IsInternal] = 0 OR [Kind] = 0");
        });

        builder.HasKey(comment => comment.Id);
        builder.Property(comment => comment.Body).HasMaxLength(2000).IsRequired();
        builder.Property(comment => comment.IsInternal).HasDefaultValue(false);
        builder.Property(comment => comment.Kind).HasDefaultValue(CommentKind.Reply);

        builder.HasOne(comment => comment.Request).WithMany().HasForeignKey(comment => comment.RequestId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(comment => comment.Author).WithMany().HasForeignKey(comment => comment.AuthorId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(comment => new { comment.RequestId, comment.CreatedAt, comment.Id })
            .HasDatabaseName("IX_RequestComments_Request");
    }
}
