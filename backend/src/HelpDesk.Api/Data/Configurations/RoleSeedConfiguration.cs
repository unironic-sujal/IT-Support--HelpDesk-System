using HelpDesk.Api.Domain.Constants;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HelpDesk.Api.Data.Configurations;

public sealed class RoleSeedConfiguration : IEntityTypeConfiguration<IdentityRole<int>>
{
    public void Configure(EntityTypeBuilder<IdentityRole<int>> builder)
    {
        builder.HasData(
            new IdentityRole<int> { Id = 1, Name = Roles.Requester, NormalizedName = "REQUESTER", ConcurrencyStamp = "5b0c1a7e-0001-4a3f-9d10-000000000001" },
            new IdentityRole<int> { Id = 2, Name = Roles.Assignee, NormalizedName = "ASSIGNEE", ConcurrencyStamp = "5b0c1a7e-0002-4a3f-9d10-000000000002" },
            new IdentityRole<int> { Id = 3, Name = Roles.Admin, NormalizedName = "ADMIN", ConcurrencyStamp = "5b0c1a7e-0003-4a3f-9d10-000000000003" });
    }
}
