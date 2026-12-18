using HelpDesk.Api.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HelpDesk.Api.Data.Configurations;

public sealed class PasswordResetTokenConfiguration : IEntityTypeConfiguration<PasswordResetToken>
{
    public void Configure(EntityTypeBuilder<PasswordResetToken> builder)
    {
        builder.ToTable("PasswordResetTokens");
        builder.HasKey(token => token.Id);

        builder.Property(token => token.TokenHash).HasMaxLength(64).IsUnicode(false).IsRequired();

        // Two people using the same link at the same moment: the save that finds the link already used fails, so only one wins.
        builder.Property(token => token.UsedAt).IsConcurrencyToken();

        builder.HasOne(token => token.User).WithMany().HasForeignKey(token => token.UserId).OnDelete(DeleteBehavior.Restrict);

        // The link is looked up by the hash of its token.
        builder.HasIndex(token => token.TokenHash).IsUnique().HasDatabaseName("UX_PasswordResetTokens_TokenHash");

        // "Was a link sent to this person a moment ago?"
        builder.HasIndex(token => new { token.UserId, token.CreatedAt }).HasDatabaseName("IX_PasswordResetTokens_User_Created");
    }
}
