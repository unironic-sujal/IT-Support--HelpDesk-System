using HelpDesk.Api.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<ApplicationUser, IdentityRole<int>, int>(options)
{
    public DbSet<Category> Categories => Set<Category>();

    public DbSet<SubCategory> SubCategories => Set<SubCategory>();

    public DbSet<AssigneeSubCategory> AssigneeSubCategories => Set<AssigneeSubCategory>();

    public DbSet<AppSetting> AppSettings => Set<AppSetting>();

    public DbSet<Request> Requests => Set<Request>();

    public DbSet<RequestHistory> RequestHistories => Set<RequestHistory>();

    public DbSet<RequestComment> RequestComments => Set<RequestComment>();

    public DbSet<RequestApproval> RequestApprovals => Set<RequestApproval>();

    public DbSet<Attachment> Attachments => Set<Attachment>();

    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    public DbSet<Notification> Notifications => Set<Notification>();

    public DbSet<RequestRating> RequestRatings => Set<RequestRating>();

    public DbSet<AiInteraction> AiInteractions => Set<AiInteraction>();

    public DbSet<ReplyReminder> ReplyReminders => Set<ReplyReminder>();

    public DbSet<SlaWarning> SlaWarnings => Set<SlaWarning>();

    public DbSet<ReassignAsk> ReassignAsks => Set<ReassignAsk>();

    public DbSet<RevokedToken> RevokedTokens => Set<RevokedToken>();

    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();

    public DbSet<SignInEvent> SignInEvents => Set<SignInEvent>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
        builder.HasSequence<int>("RequestNumberSeq", "dbo").StartsAt(1).IncrementsBy(1);

        UtcDateTimeOffsetConvention.Apply(builder);
    }
}
