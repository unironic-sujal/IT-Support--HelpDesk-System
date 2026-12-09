using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Services;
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
        return (new RequestService(db, settings.Object, clock), db, clock);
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
