using HelpDesk.Api.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HelpDesk.Api.Data.Configurations;

public sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.ToTable("Notifications");

        builder.HasKey(notification => notification.Id);
        builder.Property(notification => notification.Type).HasMaxLength(40).IsRequired();
        builder.Property(notification => notification.Title).HasMaxLength(150).IsRequired();
        builder.Property(notification => notification.Body).HasMaxLength(400);
        builder.Property(notification => notification.Reference).HasMaxLength(30);
        builder.Property(notification => notification.RequestTitle).HasMaxLength(200);

        builder.HasOne(notification => notification.User).WithMany().HasForeignKey(notification => notification.UserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(notification => notification.Request).WithMany().HasForeignKey(notification => notification.RequestId).OnDelete(DeleteBehavior.Cascade);

        // The bell's two questions: the newest lines of one person, and how many of theirs are unread.
        builder.HasIndex(notification => new { notification.UserId, notification.CreatedAt, notification.Id }).HasDatabaseName("IX_Notifications_User");
        builder.HasIndex(notification => new { notification.UserId, notification.ReadAt }).HasDatabaseName("IX_Notifications_Unread");
    }
}
