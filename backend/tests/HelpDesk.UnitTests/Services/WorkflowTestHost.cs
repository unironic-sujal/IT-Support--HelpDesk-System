using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Ai;
using HelpDesk.Api.Infrastructure.Email;
using HelpDesk.Api.Services;
using HelpDesk.Api.Services.Notifications;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace HelpDesk.UnitTests.Services;

public sealed class RecordingOutbox : IEmailOutbox
{
    public List<OutboundEmail> Sent { get; } = [];

    public void Enqueue(OutboundEmail email) => Sent.Add(email);
}

/// <summary>Keeps attachment bytes in memory, so tests can see what was stored and what was not.</summary>
public sealed class InMemoryStorage : HelpDesk.Api.Services.Attachments.IAttachmentStorage
{
    public Dictionary<string, byte[]> Files { get; } = [];

    public Task SaveAsync(string storedName, byte[] content, CancellationToken cancellationToken)
    {
        Files[storedName] = content;
        return Task.CompletedTask;
    }

    public Stream? Open(string storedName) => Files.TryGetValue(storedName, out var bytes) ? new MemoryStream(bytes) : null;

    public void Delete(string storedName) => Files.Remove(storedName);

    public void Clear() => Files.Clear();
}

/// <summary>An in-memory database with one user per role, a fixed clock and the services under test.</summary>
public sealed class WorkflowTestHost
{
    public const int Ravi = 101;
    public const int Priya = 102;
    public const int Sam = 103;
    public const int Neha = 105;
    public const int Asha = 104;
    public const int Meera = 106;

    /// <summary>The AI service the requests use. By default it is unavailable, so the fallback paths run.</summary>
    public Mock<IAiService> Ai { get; } = new();

    private WorkflowTestHost(AppDbContext db, FakeTimeProvider clock, ISettingsService settings)
    {
        Db = db;
        Clock = clock;
        Settings = settings;
        var notifier = new RequestNotifier(
            db,
            Outbox,
            Options.Create(new NotificationOptions { PublicBaseUrl = "https://helpdesk.test" }),
            clock,
            NullLogger<RequestNotifier>.Instance);
        Ai
            .Setup(ai => ai.SummarizeAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AiResult<string>("unused", true, RuleBasedAiProvider.Name));
        Ai
            .Setup(ai => ai.CheckReasonAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AiResult<ReasonCheck>(new ReasonCheck(true, "unused"), true, RuleBasedAiProvider.Name));
        var approvalService = new ApprovalService(db);
        var assignment = new AssignmentService(db);
        Requests = new RequestService(db, settings, assignment, approvalService, new AiAssistService(db, Ai.Object), clock, notifier);
        Workflow = new RequestWorkflowService(db, Requests, approvalService, settings, clock, notifier);
        ReassignAsks = new ReassignAskService(db, Requests, clock, notifier);
        Approvals = new ApprovalDecisionService(db, Requests, assignment, settings, clock, notifier);
        Comments = new CommentService(db, clock, notifier);
        Ratings = new RatingService(db, Requests, clock, notifier);
        Reports = new ReportService(db, settings, clock, new AiFeatures(settings));
        Storage = new InMemoryStorage();
        Attachments = new AttachmentService(db, Storage, settings, clock, NullLogger<AttachmentService>.Instance);
        Reminders = new ApprovalReminderService(db, settings, clock, notifier, NullLogger<ApprovalReminderService>.Instance);
        ReplyReminders = new ReplyReminderService(db, settings, clock, notifier, NullLogger<ReplyReminderService>.Instance);
        SlaWarnings = new SlaWarningService(db, clock, notifier, NullLogger<SlaWarningService>.Instance);
    }

    public AppDbContext Db { get; }

    public ISettingsService Settings { get; }

    /// <summary>Every email the automation queued, in order.</summary>
    public RecordingOutbox Outbox { get; } = new();

    public FakeTimeProvider Clock { get; }

    public RequestService Requests { get; }

    public RequestWorkflowService Workflow { get; }

    public ReassignAskService ReassignAsks { get; }

    public ApprovalDecisionService Approvals { get; }

    public CommentService Comments { get; }

    public RatingService Ratings { get; }

    public ApprovalReminderService Reminders { get; }

    public ReplyReminderService ReplyReminders { get; }

    public SlaWarningService SlaWarnings { get; }

    public ReportService Reports { get; }

    public InMemoryStorage Storage { get; }

    public AttachmentService Attachments { get; }

    public static async Task<WorkflowTestHost> CreateAsync()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var users = new (int Id, string Name, string Role)[]
        {
            (Ravi, "Ravi Requester", Roles.Requester),
            (Priya, "Priya Requester", Roles.Requester),
            (Sam, "Sam Assignee", Roles.Assignee),
            (Neha, "Neha Assignee", Roles.Assignee),
            (Asha, "Asha Admin", Roles.Admin),
            (Meera, "Meera Manager", Roles.Requester),
        };

        // Ravi reports to Meera. Priya has no manager, so an Admin approves her requests (DD-12).
        foreach (var (id, name, role) in users)
        {
            db.Users.Add(new ApplicationUser { Id = id, UserName = name, Email = $"{id}@helpdesk.local", FullName = name, CreatedAt = DateTimeOffset.UtcNow, ReportingManagerId = id == Ravi ? Meera : null });
            var roleId = await db.Roles.Where(item => item.Name == role).Select(item => item.Id).SingleAsync();
            db.UserRoles.Add(new IdentityUserRole<int> { UserId = id, RoleId = roleId });
        }

        await db.SaveChangesAsync();

        var settings = new Mock<ISettingsService>();
        settings.Setup(s => s.GetBool(SettingKeys.AiIntakeEnabled)).Returns(true);
        settings.Setup(s => s.GetBool(SettingKeys.AiAssigneeSuggestionEnabled)).Returns(true);
        settings.Setup(s => s.GetBool(SettingKeys.AiWorkbenchEnabled)).Returns(true);
        settings.Setup(s => s.GetBool(SettingKeys.AiDigestEnabled)).Returns(true);
        settings.Setup(s => s.GetInt(SettingKeys.SlaAtRiskPercent)).Returns(80);
        settings.Setup(s => s.GetInt(SettingKeys.ApprovalReminderAfterWorkingDays)).Returns(2);
        settings.Setup(s => s.GetInt(SettingKeys.ReplyReminderAfterWorkingDays)).Returns(2);
        settings.Setup(s => s.GetInt(SettingKeys.ReportsVpnExpiringSoonDays)).Returns(14);
        settings.Setup(s => s.GetInt(SettingKeys.UploadMaxFileSizeBytes)).Returns(5 * 1024 * 1024);
        settings.Setup(s => s.GetInt(SettingKeys.UploadMaxFilesPerRequest)).Returns(5);
        settings.Setup(s => s.GetString(SettingKeys.UploadAllowedExtensions)).Returns("png,jpg,jpeg,pdf,txt,log");
        settings.Setup(s => s.GetString(SettingKeys.CalendarWorkingDays)).Returns("Mon,Tue,Wed,Thu,Fri");
        settings
            .Setup(s => s.GetSlaTargetMinutes(It.IsAny<Priority>()))
            .Returns((Priority priority) => priority switch
            {
                Priority.Critical => 240,
                Priority.High => 480,
                Priority.Medium => 1440,
                _ => 4320,
            });

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
        return new WorkflowTestHost(db, clock, settings.Object);
    }

    /// <summary>A Hardware request (Medium) by Ravi.</summary>
    public async Task<int> RaiseHardwareAsync(int? assigneeId = Sam)
    {
        var created = await Requests.CreateAsync(
            Ravi,
            new CreateRequestDto("Laptop will not boot", "It shows a black screen after the update.", 1, "LT-0042", DeviceType.Laptop, null),
            CancellationToken.None);
        return await AssignAsync(created.Id, assigneeId);
    }

    /// <summary>An Outage request (High, minimum High) by Ravi.</summary>
    public async Task<int> RaiseOutageAsync(int? assigneeId = Sam)
    {
        var created = await Requests.CreateAsync(
            Ravi,
            new CreateRequestDto("Mail server is down", "Nobody in the office can send mail.", 4, null, null, null),
            CancellationToken.None);
        return await AssignAsync(created.Id, assigneeId);
    }

    /// <summary>A VPN Access request for three months from the first of next week, raised by the given user.</summary>
    public Task<RequestDetailDto> RaiseVpnAsync(int requesterId = Ravi, decimal months = 3) =>
        Requests.CreateAsync(
            requesterId,
            new CreateRequestDto(
                "VPN access for a client project",
                "I need to work from the client site.",
                7,
                null,
                null,
                null,
                months,
                new DateOnly(2026, 12, 7),
                "Client project that needs the internal systems."),
            CancellationToken.None);

    public Task<RequestDetailDto> StartAsync(int id, int actor = Sam, string role = Roles.Assignee) =>
        Workflow.ChangeStatusAsync(actor, role, id, new ChangeStatusDto(RequestStatus.InProgress, null, null, null), CancellationToken.None);

    public Task<RequestDetailDto> ResolveAsync(int id, int actor = Sam, string role = Roles.Assignee) =>
        Workflow.ChangeStatusAsync(actor, role, id, new ChangeStatusDto(RequestStatus.Resolved, null, "Replaced the battery.", null), CancellationToken.None);

    private async Task<int> AssignAsync(int id, int? assigneeId)
    {
        var request = await Db.Requests.SingleAsync(item => item.Id == id);
        request.AssigneeId = assigneeId;
        await Db.SaveChangesAsync();
        return id;
    }
}
