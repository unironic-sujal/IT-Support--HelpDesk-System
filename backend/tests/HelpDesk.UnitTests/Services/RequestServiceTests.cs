using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Ai;
using HelpDesk.Api.Services;
using HelpDesk.Api.Services.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;

namespace HelpDesk.UnitTests.Services;

public class RequestServiceTests
{
    private const int Ravi = 101;
    private const int Priya = 102;
    private const int Sam = 103;
    private const int Asha = 104;

    private static async Task<(RequestService Sut, AppDbContext Db, FakeTimeProvider Clock)> CreateAsync()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();

        foreach (var (id, name) in new[] { (Ravi, "Ravi Requester"), (Priya, "Priya Requester"), (Sam, "Sam Assignee"), (Asha, "Asha Admin") })
        {
            db.Users.Add(new ApplicationUser
            {
                Id = id,
                UserName = name,
                Email = $"{id}@helpdesk.local",
                FullName = name,
                CreatedAt = DateTimeOffset.UtcNow,
            });
        }

        await db.SaveChangesAsync();

        var settings = new Mock<ISettingsService>();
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
        return (new RequestService(db, settings.Object, new AssignmentService(db), new ApprovalService(db), new AiAssistService(db, UnavailableAi()), clock, new Mock<IRequestNotifier>().Object), db, clock);
    }

    private static IAiService UnavailableAi()
    {
        var ai = new Mock<IAiService>();
        ai.Setup(item => item.SummarizeAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AiResult<string>("unused", true, RuleBasedAiProvider.Name));
        return ai.Object;
    }

    private static CreateRequestDto Hardware(string title = "Laptop will not boot") =>
        new(title, "It shows a black screen after the update.", 1, "LT-0042", DeviceType.Laptop, null);

    [Fact]
    public async Task Create_applies_the_default_priority_status_new_sla_target_and_a_created_history_row()
    {
        var (sut, db, clock) = await CreateAsync();

        var created = await sut.CreateAsync(Ravi, Hardware(), CancellationToken.None);

        Assert.Equal(Priority.Medium, created.Priority);
        Assert.Equal(RequestStatus.New, created.Status);
        Assert.Equal("Ravi Requester", created.RequesterName);

        var request = await db.Requests.SingleAsync();
        Assert.Equal(1440, request.SlaTargetMinutes);
        Assert.Equal(clock.GetUtcNow(), request.CreatedAt);

        var history = await db.RequestHistories.SingleAsync();
        Assert.Equal(HistoryEventType.Created, history.EventType);
        Assert.Equal(Ravi, history.ActorUserId);
    }

    [Fact]
    public async Task Create_for_the_outage_sub_category_defaults_to_High()
    {
        var (sut, _, _) = await CreateAsync();
        var dto = new CreateRequestDto("Mail server is down", "Nobody in the office can send mail.", 4, null, null, null);

        var created = await sut.CreateAsync(Ravi, dto, CancellationToken.None);

        Assert.Equal(Priority.High, created.Priority);
    }

    [Fact]
    public async Task Create_ignores_fields_the_sub_category_does_not_use()
    {
        var (sut, _, _) = await CreateAsync();
        var dto = new CreateRequestDto("Mail server is down", "Nobody in the office can send mail.", 4, "LT-0042", DeviceType.Laptop, "Mail");

        var created = await sut.CreateAsync(Ravi, dto, CancellationToken.None);

        Assert.Null(created.AssetTag);
        Assert.Null(created.DeviceType);
        Assert.Null(created.TargetSystem);
    }

    [Fact]
    public async Task Create_trims_the_title_and_description()
    {
        var (sut, _, _) = await CreateAsync();
        var dto = new CreateRequestDto("  Laptop will not boot  ", "  It shows a black screen.  ", 1, "LT-0042", DeviceType.Laptop, null);

        var created = await sut.CreateAsync(Ravi, dto, CancellationToken.None);

        Assert.Equal("Laptop will not boot", created.Title);
        Assert.Equal("It shows a black screen.", created.Description);
    }

    [Fact]
    public async Task GetMine_returns_only_the_requesters_own_newest_first_and_pages()
    {
        var (sut, _, clock) = await CreateAsync();
        await sut.CreateAsync(Ravi, Hardware("First request"), CancellationToken.None);
        clock.Advance(TimeSpan.FromMinutes(1));
        await sut.CreateAsync(Priya, Hardware("Priya request"), CancellationToken.None);
        clock.Advance(TimeSpan.FromMinutes(1));
        await sut.CreateAsync(Ravi, Hardware("Second request"), CancellationToken.None);
        clock.Advance(TimeSpan.FromMinutes(1));
        await sut.CreateAsync(Ravi, Hardware("Third request"), CancellationToken.None);

        var first = await sut.GetMineAsync(Ravi, new MyRequestsQuery { Page = 1, PageSize = 2 }, CancellationToken.None);
        var second = await sut.GetMineAsync(Ravi, new MyRequestsQuery { Page = 2, PageSize = 2 }, CancellationToken.None);

        Assert.Equal(3, first.TotalCount);
        Assert.Equal(new[] { "Third request", "Second request" }, first.Items.Select(item => item.Title));
        Assert.Equal(new[] { "First request" }, second.Items.Select(item => item.Title));
    }

    [Fact]
    public async Task GetMine_filters_by_status_priority_sub_category_and_search()
    {
        var (sut, db, _) = await CreateAsync();
        await sut.CreateAsync(Ravi, Hardware("Dock is dead"), CancellationToken.None);
        await sut.CreateAsync(Ravi, new CreateRequestDto("Mail server is down", "Nobody in the office can send mail.", 4, null, null, null), CancellationToken.None);
        await sut.CreateAsync(Ravi, Hardware("Monitor flickers"), CancellationToken.None);
        var resolved = await db.Requests.SingleAsync(request => request.Title == "Monitor flickers");
        resolved.Status = RequestStatus.Resolved;
        resolved.ResolvedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();

        var byStatus = await sut.GetMineAsync(Ravi, new MyRequestsQuery { Status = RequestStatus.Resolved }, CancellationToken.None);
        var byPriority = await sut.GetMineAsync(Ravi, new MyRequestsQuery { Priority = Priority.High }, CancellationToken.None);
        var bySubCategory = await sut.GetMineAsync(Ravi, new MyRequestsQuery { SubCategoryId = 1 }, CancellationToken.None);
        var bySearch = await sut.GetMineAsync(Ravi, new MyRequestsQuery { Search = "mail" }, CancellationToken.None);
        var combined = await sut.GetMineAsync(Ravi, new MyRequestsQuery { SubCategoryId = 1, Status = RequestStatus.New }, CancellationToken.None);

        Assert.Equal(new[] { "Monitor flickers" }, byStatus.Items.Select(item => item.Title));
        Assert.Equal(new[] { "Mail server is down" }, byPriority.Items.Select(item => item.Title));
        Assert.Equal(2, bySubCategory.TotalCount);
        Assert.Equal(new[] { "Mail server is down" }, bySearch.Items.Select(item => item.Title));
        Assert.Equal(new[] { "Dock is dead" }, combined.Items.Select(item => item.Title));
    }

    [Fact]
    public async Task GetMine_filters_by_created_date_range_in_UTC_and_includes_the_last_day()
    {
        var (sut, _, clock) = await CreateAsync();
        await sut.CreateAsync(Ravi, Hardware("Created on the first"), CancellationToken.None);
        clock.Advance(TimeSpan.FromDays(1) + TimeSpan.FromHours(14));
        await sut.CreateAsync(Ravi, Hardware("Created on the second"), CancellationToken.None);
        clock.Advance(TimeSpan.FromDays(3));
        await sut.CreateAsync(Ravi, Hardware("Created on the fifth"), CancellationToken.None);

        var range = await sut.GetMineAsync(
            Ravi,
            new MyRequestsQuery { CreatedFrom = new DateOnly(2026, 12, 2), CreatedTo = new DateOnly(2026, 12, 2) },
            CancellationToken.None);
        var open = await sut.GetMineAsync(Ravi, new MyRequestsQuery { CreatedFrom = new DateOnly(2026, 12, 2) }, CancellationToken.None);

        Assert.Equal(new[] { "Created on the second" }, range.Items.Select(item => item.Title));
        Assert.Equal(2, open.TotalCount);
    }

    [Fact]
    public async Task GetMine_filters_never_show_another_requesters_requests()
    {
        var (sut, _, _) = await CreateAsync();
        await sut.CreateAsync(Priya, Hardware("Priya laptop"), CancellationToken.None);

        var result = await sut.GetMineAsync(Ravi, new MyRequestsQuery { Search = "Priya", SubCategoryId = 1 }, CancellationToken.None);

        Assert.Empty(result.Items);
        Assert.Equal(0, result.TotalCount);
    }

    [Fact]
    public async Task GetMine_sorts_by_priority_most_urgent_first_when_ascending()
    {
        var (sut, _, clock) = await CreateAsync();
        await sut.CreateAsync(Ravi, Hardware("Medium one"), CancellationToken.None);
        clock.Advance(TimeSpan.FromMinutes(1));
        await sut.CreateAsync(Ravi, new CreateRequestDto("Mail server is down", "Nobody in the office can send mail.", 4, null, null, null), CancellationToken.None);
        clock.Advance(TimeSpan.FromMinutes(1));
        await sut.CreateAsync(Ravi, new CreateRequestDto("Printer jam", "Paper is stuck in the tray.", 9, "PR-0092", DeviceType.Printer, null), CancellationToken.None);

        var urgentFirst = await sut.GetMineAsync(Ravi, new MyRequestsQuery { Sort = RequestSortField.Priority, Descending = false }, CancellationToken.None);
        var oldestFirst = await sut.GetMineAsync(Ravi, new MyRequestsQuery { Sort = RequestSortField.Created, Descending = false }, CancellationToken.None);

        Assert.Equal(new[] { "Mail server is down", "Medium one", "Printer jam" }, urgentFirst.Items.Select(item => item.Title));
        Assert.Equal(new[] { "Medium one", "Mail server is down", "Printer jam" }, oldestFirst.Items.Select(item => item.Title));
    }

    [Fact]
    public async Task GetMine_includes_the_asset_tag_and_hold_reason_for_the_list()
    {
        var (sut, db, _) = await CreateAsync();
        await sut.CreateAsync(Ravi, Hardware("Dock is dead"), CancellationToken.None);
        var request = await db.Requests.SingleAsync();
        request.Status = RequestStatus.BlockedWaitingForApproval;
        request.HoldReason = HoldReason.Information;
        await db.SaveChangesAsync();

        var item = (await sut.GetMineAsync(Ravi, new MyRequestsQuery(), CancellationToken.None)).Items.Single();

        Assert.Equal("LT-0042", item.AssetTag);
        Assert.Equal(HoldReason.Information, item.HoldReason);
    }

    [Fact]
    public async Task GetMineSummary_counts_active_waiting_and_recently_resolved_requests_of_the_requester_only()
    {
        var (sut, db, clock) = await CreateAsync();
        foreach (var title in new[] { "Active one", "Waiting one", "Resolved recently", "Resolved long ago" })
        {
            await sut.CreateAsync(Ravi, Hardware(title), CancellationToken.None);
        }

        await sut.CreateAsync(Priya, Hardware("Not mine"), CancellationToken.None);
        var now = clock.GetUtcNow();
        var waiting = await db.Requests.SingleAsync(request => request.Title == "Waiting one");
        waiting.Status = RequestStatus.BlockedWaitingForApproval;
        waiting.HoldReason = HoldReason.Approval;
        var recent = await db.Requests.SingleAsync(request => request.Title == "Resolved recently");
        recent.Status = RequestStatus.Resolved;
        recent.ResolvedAt = now.AddDays(-5);
        var old = await db.Requests.SingleAsync(request => request.Title == "Resolved long ago");
        old.Status = RequestStatus.Resolved;
        old.ResolvedAt = now.AddDays(-45);
        await db.SaveChangesAsync();

        var summary = await sut.GetMineSummaryAsync(Ravi, CancellationToken.None);

        Assert.Equal(2, summary.Active);
        Assert.Equal(1, summary.WaitingForResponse);
        Assert.Equal(1, summary.ResolvedLast30Days);
        Assert.Equal(0, summary.NeedsReply);
        Assert.Equal(4, summary.Total);
        Assert.Equal(1, summary.New);
        Assert.Equal(0, summary.InProgress);
        Assert.Equal(2, summary.Resolved);
    }

    [Fact]
    public async Task Only_a_request_that_waits_for_the_requesters_answer_needs_a_reply_and_the_filter_lists_just_those()
    {
        var (sut, db, _) = await CreateAsync();
        foreach (var title in new[] { "Plain open", "Asked for info", "Needs approval", "Third party" })
        {
            await sut.CreateAsync(Ravi, Hardware(title), CancellationToken.None);
        }

        await sut.CreateAsync(Priya, Hardware("Not mine"), CancellationToken.None);
        foreach (var (title, reason) in new[] { ("Asked for info", HoldReason.Information), ("Needs approval", HoldReason.Approval), ("Third party", HoldReason.ThirdParty) })
        {
            var request = await db.Requests.SingleAsync(item => item.Title == title);
            request.Status = RequestStatus.BlockedWaitingForApproval;
            request.HoldReason = reason;
        }

        var other = await db.Requests.SingleAsync(item => item.Title == "Not mine");
        other.Status = RequestStatus.BlockedWaitingForApproval;
        other.HoldReason = HoldReason.Information;
        await db.SaveChangesAsync();

        var waiting = await sut.GetMineAsync(Ravi, new MyRequestsQuery { NeedsReply = true }, CancellationToken.None);
        var everything = await sut.GetMineAsync(Ravi, new MyRequestsQuery(), CancellationToken.None);
        var summary = await sut.GetMineSummaryAsync(Ravi, CancellationToken.None);

        Assert.Equal(["Asked for info"], waiting.Items.Select(item => item.Title));
        Assert.Equal(4, everything.TotalCount);
        Assert.Equal(1, summary.NeedsReply);
    }

    [Fact]
    public async Task The_open_filter_lists_every_request_that_is_not_resolved_and_only_the_requesters_own()
    {
        var (sut, db, _) = await CreateAsync();
        foreach (var title in new[] { "Just raised", "Being worked on", "On hold", "Done" })
        {
            await sut.CreateAsync(Ravi, Hardware(title), CancellationToken.None);
        }

        await sut.CreateAsync(Priya, Hardware("Not mine"), CancellationToken.None);
        (await db.Requests.SingleAsync(item => item.Title == "Being worked on")).Status = RequestStatus.InProgress;
        (await db.Requests.SingleAsync(item => item.Title == "On hold")).Status = RequestStatus.BlockedWaitingForApproval;
        (await db.Requests.SingleAsync(item => item.Title == "Done")).Status = RequestStatus.Resolved;
        await db.SaveChangesAsync();

        var open = await sut.GetMineAsync(Ravi, new MyRequestsQuery { Open = true }, CancellationToken.None);
        var openResolved = await sut.GetMineAsync(Ravi, new MyRequestsQuery { Open = true, Status = RequestStatus.Resolved }, CancellationToken.None);
        var everything = await sut.GetMineAsync(Ravi, new MyRequestsQuery(), CancellationToken.None);

        Assert.Equal(["Being worked on", "Just raised", "On hold"], open.Items.Select(item => item.Title).Order());
        Assert.Equal(0, openResolved.TotalCount);
        Assert.Equal(4, everything.TotalCount);
    }

    [Fact]
    public async Task GetMineSummary_is_all_zero_for_a_requester_without_requests()
    {
        var (sut, _, _) = await CreateAsync();

        var summary = await sut.GetMineSummaryAsync(Ravi, CancellationToken.None);

        Assert.Equal(new MyRequestsSummaryDto(0, 0, 0, 0, 0, 0, 0, 0), summary);
    }

    [Fact]
    public async Task Details_include_the_sla_target_minutes()
    {
        var (sut, _, _) = await CreateAsync();

        var created = await sut.CreateAsync(Ravi, Hardware(), CancellationToken.None);

        Assert.Equal(1440, created.SlaTargetMinutes);
    }

    [Theory]
    [InlineData(Ravi, Roles.Requester, true)]
    [InlineData(Priya, Roles.Requester, false)]
    [InlineData(Sam, Roles.Assignee, false)]
    [InlineData(Asha, Roles.Admin, true)]
    public async Task Details_and_history_are_visible_to_the_owner_and_Admin_only(int userId, string role, bool allowed)
    {
        var (sut, _, _) = await CreateAsync();
        var created = await sut.CreateAsync(Ravi, Hardware(), CancellationToken.None);

        if (allowed)
        {
            var detail = await sut.GetByIdAsync(userId, role, created.Id, CancellationToken.None);
            Assert.Equal(created.Id, detail.Id);
            Assert.Single(await sut.GetHistoryAsync(userId, role, created.Id, CancellationToken.None));
        }
        else
        {
            await Assert.ThrowsAsync<NotFoundException>(() => sut.GetByIdAsync(userId, role, created.Id, CancellationToken.None));
            await Assert.ThrowsAsync<NotFoundException>(() => sut.GetHistoryAsync(userId, role, created.Id, CancellationToken.None));
        }
    }

    [Fact]
    public async Task A_request_that_does_not_exist_is_a_404_even_for_an_Admin()
    {
        var (sut, _, _) = await CreateAsync();

        await Assert.ThrowsAsync<NotFoundException>(() => sut.GetByIdAsync(Asha, Roles.Admin, 9999, CancellationToken.None));
    }
}
