using HelpDesk.Api.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HelpDesk.Api.Data.Configurations;

public sealed class AttachmentConfiguration : IEntityTypeConfiguration<Attachment>
{
    public void Configure(EntityTypeBuilder<Attachment> builder)
    {
        builder.ToTable("Attachments", table => table.HasCheckConstraint("CK_Attachments_Size", "[SizeBytes] > 0"));

        builder.HasKey(attachment => attachment.Id);
        builder.Property(attachment => attachment.OriginalFileName).HasMaxLength(255).IsRequired();
        builder.Property(attachment => attachment.StoredFileName).HasMaxLength(100).IsRequired();
        builder.Property(attachment => attachment.ContentType).HasMaxLength(100).IsRequired();

        builder.HasOne(attachment => attachment.Request).WithMany().HasForeignKey(attachment => attachment.RequestId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(attachment => attachment.UploadedBy).WithMany().HasForeignKey(attachment => attachment.UploadedById).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(attachment => attachment.StoredFileName).IsUnique().HasDatabaseName("UX_Attachments_StoredFileName");
        builder.HasIndex(attachment => attachment.RequestId).HasDatabaseName("IX_Attachments_Request");
    }
}
