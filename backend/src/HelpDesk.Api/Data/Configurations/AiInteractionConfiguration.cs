using HelpDesk.Api.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HelpDesk.Api.Data.Configurations;

public sealed class AiInteractionConfiguration : IEntityTypeConfiguration<AiInteraction>
{
    public void Configure(EntityTypeBuilder<AiInteraction> builder)
    {
        builder.ToTable("AiInteractions", table =>
        {
            table.HasCheckConstraint("CK_AiInteractions_Kind", "[Kind] BETWEEN 1 AND 7");
            table.HasCheckConstraint("CK_AiInteractions_Outcome", "[Outcome] BETWEEN 1 AND 2");
        });

        builder.HasKey(interaction => interaction.Id);
        builder.Property(interaction => interaction.Provider).HasMaxLength(30).IsRequired();

        builder.HasOne(interaction => interaction.User).WithMany().HasForeignKey(interaction => interaction.UserId).OnDelete(DeleteBehavior.Restrict);

        // A request that is removed (only the test reset does) takes its records with it; nothing else points at them.
        builder.HasOne(interaction => interaction.Request).WithMany().HasForeignKey(interaction => interaction.RequestId).OnDelete(DeleteBehavior.Cascade);

        // The dashboard counts the last days per kind.
        builder.HasIndex(interaction => new { interaction.Kind, interaction.CreatedAt }).HasDatabaseName("IX_AiInteractions_Kind");
    }
}
