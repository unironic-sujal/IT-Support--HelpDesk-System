using System.Text;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Services;
using HelpDesk.Api.Validators;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using static HelpDesk.UnitTests.Services.WorkflowTestHost;

namespace HelpDesk.UnitTests.Services;

public class SignInHistoryServiceTests
{
    private static readonly DateTimeOffset Day1 = new(2026, 3, 1, 9, 0, 0, TimeSpan.Zero);

    private static async Task<(SignInHistoryService Sut, WorkflowTestHost Host)> CreateAsync(params SignInEvent[] events)
    {
        var host = await WorkflowTestHost.CreateAsync();
        host.Db.SignInEvents.AddRange(events.Length > 0 ? events :
        [
            Event(Ravi, "ravi@helpdesk.local", SignInOutcome.SignedIn, "203.0.113.7", Day1),
            Event(Priya, "priya@helpdesk.local", SignInOutcome.WrongPassword, "198.51.100.4", Day1.AddDays(1)),
            Event(Priya, "priya@helpdesk.local", SignInOutcome.AccountLocked, "198.51.100.4", Day1.AddDays(2)),
            Event(null, "stranger@example.com", SignInOutcome.UnknownAccount, "198.51.100.9", Day1.AddDays(3)),
        ]);
        await host.Db.SaveChangesAsync();
        return (new SignInHistoryService(host.Db, host.Clock, NullLogger<SignInHistoryService>.Instance), host);
    }

    private static SignInEvent Event(int? userId, string email, SignInOutcome outcome, string ip, DateTimeOffset at) =>
        new() { UserId = userId, Email = email, Outcome = outcome, IpAddress = ip, Device = "Chrome on Windows", CreatedAt = at };

    [Fact]
    public async Task The_newest_line_comes_first_and_an_unknown_address_has_no_name()
    {
        var (sut, _) = await CreateAsync();

        var page = await sut.ListAsync(new SignInHistoryQuery(), default);

        Assert.Equal(4, page.TotalCount);
        Assert.Equal(
            [SignInOutcome.UnknownAccount, SignInOutcome.AccountLocked, SignInOutcome.WrongPassword, SignInOutcome.SignedIn],
            page.Items.Select(item => item.Outcome));
        Assert.Equal((null, "stranger@example.com"), (page.Items[0].UserName, page.Items[0].Email));
        Assert.Equal(("Ravi Requester", "203.0.113.7", "Chrome on Windows"), (page.Items[3].UserName, page.Items[3].IpAddress, page.Items[3].Device));
    }

    [Theory]
    [InlineData("", 4)]
    [InlineData("Failed", 3)]
    [InlineData("SignedIn", 1)]
    [InlineData("AccountLocked", 1)]
    [InlineData("InactiveAccount", 0)]
    public async Task The_result_filter_keeps_one_outcome_or_every_refusal(string result, int expected)
    {
        var (sut, _) = await CreateAsync();

        Assert.Equal(expected, (await sut.ListAsync(new SignInHistoryQuery { Result = result }, default)).TotalCount);
    }

    [Theory]
    [InlineData("Ravi Req", 1)]
    [InlineData("priya@", 2)]
    [InlineData("198.51.100.", 3)]
    [InlineData(" stranger ", 1)]
    [InlineData("nobody", 0)]
    public async Task The_search_looks_in_the_name_the_address_and_the_ip_address(string search, int expected)
    {
        var (sut, _) = await CreateAsync();

        Assert.Equal(expected, (await sut.ListAsync(new SignInHistoryQuery { Search = search }, default)).TotalCount);
    }

    [Fact]
    public async Task The_date_range_includes_both_end_days_in_full()
    {
        var (sut, _) = await CreateAsync(
            Event(Ravi, "a@x.test", SignInOutcome.SignedIn, "::1", new(2026, 3, 1, 23, 59, 59, TimeSpan.Zero)),
            Event(Ravi, "b@x.test", SignInOutcome.SignedIn, "::1", new(2026, 3, 2, 0, 0, 0, TimeSpan.Zero)),
            Event(Ravi, "c@x.test", SignInOutcome.SignedIn, "::1", new(2026, 3, 3, 23, 59, 59, TimeSpan.Zero)),
            Event(Ravi, "d@x.test", SignInOutcome.SignedIn, "::1", new(2026, 3, 4, 0, 0, 0, TimeSpan.Zero)));

        var page = await sut.ListAsync(new SignInHistoryQuery { From = new DateOnly(2026, 3, 2), To = new DateOnly(2026, 3, 3) }, default);

        Assert.Equal(["c@x.test", "b@x.test"], page.Items.Select(item => item.Email));
    }

    [Fact]
    public async Task Paging_returns_the_requested_slice_and_the_full_total()
    {
        var (sut, _) = await CreateAsync();

        var page = await sut.ListAsync(new SignInHistoryQuery { Page = 2, PageSize = 3 }, default);

        Assert.Equal(4, page.TotalCount);
        Assert.Equal(SignInOutcome.SignedIn, Assert.Single(page.Items).Outcome);
    }

    [Fact]
    public async Task The_export_keeps_the_filters_and_defuses_an_address_that_looks_like_a_formula()
    {
        var (sut, _) = await CreateAsync(
            Event(null, "=cmd|x@example.com", SignInOutcome.UnknownAccount, "198.51.100.9", Day1),
            Event(Ravi, "ravi@helpdesk.local", SignInOutcome.SignedIn, "203.0.113.7", Day1));

        var export = await sut.ExportAsync(new SignInHistoryQuery { Result = "Failed" }, default);

        Assert.Equal((1, false), (export.RowCount, export.Truncated));
        Assert.Matches(@"^sign-in-history-\d{8}-\d{4}\.csv$", export.FileName);
        var lines = Encoding.UTF8.GetString(export.Content).TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("When (UTC),Result,Person,Email,IP address,Device", lines[0]);
        Assert.Equal("\"2026-03-01 09:00:00\",\"UnknownAccount\",,\"'=cmd|x@example.com\",\"198.51.100.9\",\"Chrome on Windows\"", Assert.Single(lines[1..]));
    }

    [Fact]
    public async Task Lines_older_than_90_days_are_deleted_and_newer_ones_stay()
    {
        var (sut, host) = await CreateAsync();
        host.Db.SignInEvents.RemoveRange(host.Db.SignInEvents);
        var now = host.Clock.GetUtcNow();
        // More than one part's worth, so the clean-up has to go round again.
        host.Db.SignInEvents.AddRange(Enumerable.Range(1, 1005).Select(index => Event(Ravi, "old@x.test", SignInOutcome.SignedIn, "::1", now.AddDays(-90).AddMinutes(-index))));
        host.Db.SignInEvents.Add(Event(Ravi, "kept@x.test", SignInOutcome.SignedIn, "::1", now.AddDays(-90).AddMinutes(1)));
        await host.Db.SaveChangesAsync();

        Assert.Equal(1005, await sut.DeleteOldAsync(default));
        Assert.Equal(0, await sut.DeleteOldAsync(default));

        Assert.Equal("kept@x.test", (await host.Db.SignInEvents.SingleAsync()).Email);
    }

    [Fact]
    public void A_query_is_checked_before_it_runs()
    {
        var validator = new SignInHistoryQueryValidator();

        Assert.True(validator.Validate(new SignInHistoryQuery()).IsValid);
        foreach (var result in SignInHistoryService.Results)
        {
            Assert.True(validator.Validate(new SignInHistoryQuery { Result = result }).IsValid, result);
        }

        // A number would otherwise be read as an outcome.
        Assert.False(validator.Validate(new SignInHistoryQuery { Result = "1" }).IsValid);
        Assert.False(validator.Validate(new SignInHistoryQuery { Result = "Hacked" }).IsValid);
        Assert.False(validator.Validate(new SignInHistoryQuery { Page = 0 }).IsValid);
        Assert.False(validator.Validate(new SignInHistoryQuery { PageSize = 7 }).IsValid);
        Assert.False(validator.Validate(new SignInHistoryQuery { Search = new string('a', 101) }).IsValid);
        Assert.False(validator.Validate(new SignInHistoryQuery { From = new DateOnly(2026, 3, 5), To = new DateOnly(2026, 3, 4) }).IsValid);
    }
}
