using System.Reflection;
using System.Text;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Services;
using HelpDesk.Api.Validators;
using Xunit;
using static HelpDesk.UnitTests.Services.WorkflowTestHost;

namespace HelpDesk.UnitTests.Services;

public class AuditLogServiceTests
{
    private static readonly DateTimeOffset Day1 = new(2026, 3, 1, 9, 0, 0, TimeSpan.Zero);

    private static async Task<(AuditLogService Sut, WorkflowTestHost Host)> CreateAsync()
    {
        var host = await WorkflowTestHost.CreateAsync();
        host.Db.AuditEntries.AddRange(
            Entry(AuditActions.UserCreated, Asha, Ravi, null, "Ravi Requester was created as a Requester.", Day1),
            Entry(AuditActions.PasswordSet, Asha, Priya, null, "A temporary password was set for Priya Requester.", Day1.AddDays(1)),
            Entry(AuditActions.SubCategoryCreated, Asha, null, AuditActions.SubCategorySubject, "Hardware: created.", Day1.AddDays(2)),
            Entry(AuditActions.CategoryUpdated, Meera, null, AuditActions.CategorySubject, "Category description changed.", Day1.AddDays(3)));
        await host.Db.SaveChangesAsync();
        return (new AuditLogService(host.Db, host.Clock), host);
    }

    private static AuditEntry Entry(string action, int actor, int? target, string? subject, string detail, DateTimeOffset at) =>
        new() { Action = action, ActorId = actor, TargetUserId = target, SubjectType = subject, SubjectId = subject is null ? null : 1, Detail = detail, CreatedAt = at };

    [Fact]
    public async Task The_newest_line_comes_first_and_names_who_did_what_to_whom()
    {
        var (sut, _) = await CreateAsync();

        var page = await sut.ListAsync(new AuditLogQuery(), default);

        Assert.Equal(4, page.TotalCount);
        Assert.Equal(AuditActions.CategoryUpdated, page.Items[0].Action);
        Assert.Equal("Meera Manager", page.Items[0].ActorName);
        Assert.Equal("Catalog", page.Items[0].Area);
        var password = page.Items.Single(item => item.Action == AuditActions.PasswordSet);
        Assert.Equal("Priya Requester", password.TargetName);
        Assert.Equal("Users", password.Area);
    }

    [Theory]
    [InlineData("users", 2)]
    [InlineData("catalog", 2)]
    public async Task The_area_keeps_account_lines_apart_from_catalogue_lines(string area, int expected)
    {
        var (sut, _) = await CreateAsync();

        var page = await sut.ListAsync(new AuditLogQuery { Area = area }, default);

        Assert.Equal(expected, page.TotalCount);
    }

    [Fact]
    public async Task An_action_filter_keeps_only_that_action()
    {
        var (sut, _) = await CreateAsync();

        var page = await sut.ListAsync(new AuditLogQuery { Action = AuditActions.UserCreated }, default);

        Assert.Equal(AuditActions.UserCreated, Assert.Single(page.Items).Action);
    }

    [Fact]
    public async Task The_date_range_includes_both_end_days_in_full()
    {
        var (sut, _) = await CreateAsync();

        var page = await sut.ListAsync(new AuditLogQuery { From = new DateOnly(2026, 3, 2), To = new DateOnly(2026, 3, 3) }, default);

        Assert.Equal([AuditActions.SubCategoryCreated, AuditActions.PasswordSet], page.Items.Select(item => item.Action));
    }

    [Theory]
    [InlineData("temporary password", AuditActions.PasswordSet)]
    [InlineData("Meera", AuditActions.CategoryUpdated)]
    [InlineData("Ravi", AuditActions.UserCreated)]
    public async Task The_search_looks_in_the_detail_and_in_both_names(string search, string action)
    {
        var (sut, _) = await CreateAsync();

        var page = await sut.ListAsync(new AuditLogQuery { Search = search }, default);

        Assert.Equal(action, Assert.Single(page.Items).Action);
    }

    [Fact]
    public async Task Paging_returns_the_requested_slice_and_the_full_total()
    {
        var (sut, _) = await CreateAsync();

        var page = await sut.ListAsync(new AuditLogQuery { Page = 2, PageSize = 3 }, default);

        Assert.Equal(4, page.TotalCount);
        Assert.Equal(AuditActions.UserCreated, Assert.Single(page.Items).Action);
    }

    [Fact]
    public async Task The_export_is_a_csv_with_a_header_and_one_row_per_line_and_the_same_filters()
    {
        var (sut, _) = await CreateAsync();

        var export = await sut.ExportAsync(new AuditLogQuery { Area = "users" }, default);

        Assert.Equal(2, export.RowCount);
        Assert.False(export.Truncated);
        Assert.Matches(@"^audit-log-\d{8}-\d{4}\.csv$", export.FileName);
        var text = Encoding.UTF8.GetString(export.Content).TrimStart('\uFEFF');
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("When (UTC),Area,Action,Done by,Done to,Subject,Detail", lines[0]);
        Assert.Equal(3, lines.Length);
        Assert.Contains("\"PasswordSet\",\"Asha Admin\",\"Priya Requester\"", lines[1]);
    }

    [Fact]
    public async Task A_cell_that_looks_like_a_formula_is_defused_and_quotes_are_doubled()
    {
        var host = await WorkflowTestHost.CreateAsync();
        host.Db.AuditEntries.Add(Entry(AuditActions.SubCategoryUpdated, Asha, null, AuditActions.SubCategorySubject, "=HYPERLINK(\"http://x\",\"go\")", Day1));
        await host.Db.SaveChangesAsync();
        var sut = new AuditLogService(host.Db, host.Clock);

        var export = await sut.ExportAsync(new AuditLogQuery(), default);

        var text = Encoding.UTF8.GetString(export.Content);
        Assert.Contains("\"'=HYPERLINK(\"\"http://x\"\",\"\"go\"\")\"", text);
    }

    [Fact]
    public void Every_audit_action_is_in_the_list_the_filter_accepts()
    {
        var codes = typeof(AuditActions)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string) && !field.Name.EndsWith("Subject", StringComparison.Ordinal))
            .Select(field => (string)field.GetRawConstantValue()!)
            .Order()
            .ToList();

        Assert.Equal(codes, AuditActions.All.Order());
    }
}

public class AuditLogQueryValidatorTests
{
    private readonly AuditLogQueryValidator _validator = new();

    [Fact]
    public void The_defaults_are_valid() => Assert.True(_validator.Validate(new AuditLogQuery()).IsValid);

    [Theory]
    [InlineData(0, 25)]
    [InlineData(1, 7)]
    public void A_bad_page_or_page_size_is_refused(int page, int pageSize) =>
        Assert.False(_validator.Validate(new AuditLogQuery { Page = page, PageSize = pageSize }).IsValid);

    [Fact]
    public void An_unknown_area_or_action_is_refused()
    {
        Assert.False(_validator.Validate(new AuditLogQuery { Area = "requests" }).IsValid);
        Assert.False(_validator.Validate(new AuditLogQuery { Action = "DropTable" }).IsValid);
    }

    [Fact]
    public void An_end_date_before_the_start_date_is_refused_on_the_to_field()
    {
        var result = _validator.Validate(new AuditLogQuery { From = new DateOnly(2026, 3, 5), To = new DateOnly(2026, 3, 4) });

        Assert.Contains(result.Errors, error => error.PropertyName == "To");
    }

    [Fact]
    public void Search_text_is_limited_to_100_characters() =>
        Assert.False(_validator.Validate(new AuditLogQuery { Search = new string('a', 101) }).IsValid);
}
