using HelpDesk.Api.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HelpDesk.Api.Data.Configurations;

public sealed class ReplyReminderConfiguration : IEntityTypeConfiguration<ReplyReminder>
{
    public void Configure(EntityTypeBuilder<ReplyReminder> builder)
    {
        builder.ToTable("ReplyReminders");

        // One reminder per hold: a second attempt for the same hold fails on the key instead of sending twice.
        builder.HasKey(reminder => new { reminder.RequestId, reminder.HoldStartedAt });

        builder.HasOne(reminder => reminder.Request).WithMany().HasForeignKey(reminder => reminder.RequestId).OnDelete(DeleteBehavior.Restrict);
    }
}
