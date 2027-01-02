using HelpDesk.Api.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HelpDesk.Api.Data.Configurations;

public sealed class SignInEventConfiguration : IEntityTypeConfiguration<SignInEvent>
{
    public const int DeviceLength = 60;

    public void Configure(EntityTypeBuilder<SignInEvent> builder)
    {
        builder.ToTable("SignInEvents", table => table.HasCheckConstraint("CK_SignInEvents_Outcome", "[Outcome] BETWEEN 1 AND 6"));

        builder.HasKey(item => item.Id);
        builder.Property(item => item.Email).HasMaxLength(256).IsRequired();
        // The longest way to write an IPv6 address.
        builder.Property(item => item.IpAddress).HasMaxLength(45);
        builder.Property(item => item.Device).HasMaxLength(DeviceLength).IsRequired();

        builder.HasOne(item => item.User).WithMany().HasForeignKey(item => item.UserId).OnDelete(DeleteBehavior.Restrict);

        // The list is read newest first and the old end is deleted.
        builder.HasIndex(item => new { item.CreatedAt, item.Id }).HasDatabaseName("IX_SignInEvents_CreatedAt");
        builder.HasIndex(item => new { item.UserId, item.CreatedAt }).HasDatabaseName("IX_SignInEvents_User");
    }
}
