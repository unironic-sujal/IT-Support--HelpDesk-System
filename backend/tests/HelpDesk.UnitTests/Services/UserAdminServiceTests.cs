using FluentValidation;
using FluentValidation.TestHelper;
using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Auth;
using HelpDesk.Api.Services;
using HelpDesk.Api.Validators;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace HelpDesk.UnitTests.Services;

public class UserAdminServiceTests
{
    private const string Password = "Test_Pass_1!";

    private sealed class Host
    {
        public required IUserAdminService Service { get; init; }

        public required UserManager<ApplicationUser> Users { get; init; }

        public required AppDbContext Db { get; init; }

        public required FakeTimeProvider Clock { get; init; }

        public int Admin { get; set; }

        public int Meera { get; set; }

        public int Ravi { get; set; }

        public int Sam { get; set; }

        public async Task<int> AddAsync(string name, string role, int? managerId = null, bool active = true)
        {
            var email = $"{name.Split(' ')[0].ToLowerInvariant()}@helpdesk.local";
            var user = new ApplicationUser { UserName = email, Email = email, FullName = name, IsActive = active, ReportingManagerId = managerId, CreatedAt = Clock.GetUtcNow() };
            Assert.True((await Users.CreateAsync(user, Password)).Succeeded);
            Assert.True((await Users.AddToRoleAsync(user, role)).Succeeded);
            return user.Id;
        }

        public async Task OpenRequestForAsync(int assigneeId)
        {
            Db.Requests.Add(new Request
            {
                Title = "Laptop will not boot",
                Description = "It shows a black screen.",
                SubCategoryId = 1,
                RequesterId = Ravi,
                AssigneeId = assigneeId,
                Priority = Priority.Medium,
                Status = RequestStatus.InProgress,
                CreatedAt = Clock.GetUtcNow(),
                UpdatedAt = Clock.GetUtcNow(),
            });
            await Db.SaveChangesAsync();
        }

        public async Task PendingApprovalFor(int approverId)
        {
            Db.Requests.Add(new Request { Title = "VPN", Description = "VPN request.", SubCategoryId = 7, RequesterId = Ravi, Priority = Priority.Medium, CreatedAt = Clock.GetUtcNow(), UpdatedAt = Clock.GetUtcNow() });
            await Db.SaveChangesAsync();
            var request = await Db.Requests.OrderByDescending(item => item.Id).FirstAsync();
            Db.RequestApprovals.Add(new RequestApproval { RequestId = request.Id, ApproverId = approverId, Decision = ApprovalDecision.Pending, RequestedAt = Clock.GetUtcNow() });
            await Db.SaveChangesAsync();
        }
    }

    private static async Task<Host> CreateAsync()
    {
        var databaseName = Guid.NewGuid().ToString();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(clock);
        services.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(databaseName));
        services.AddHelpDeskIdentity();
        services.AddScoped<IUserAdminService, UserAdminService>();

        var scope = services.BuildServiceProvider().CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();

        var host = new Host
        {
            Service = scope.ServiceProvider.GetRequiredService<IUserAdminService>(),
            Users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>(),
            Db = db,
            Clock = clock,
        };

        host.Admin = await host.AddAsync("Asha Admin", Roles.Admin);
        host.Meera = await host.AddAsync("Meera Manager", Roles.Requester);
        host.Ravi = await host.AddAsync("Ravi Requester", Roles.Requester, host.Meera);
        host.Sam = await host.AddAsync("Sam Assignee", Roles.Assignee, host.Admin);
        return host;
    }

    private static CreateUserDto NewUser(string email = "tess.new@helpdesk.local", string role = Roles.Requester, int? manager = null) =>
        new("Tess New", email, role, "Finance", manager, Password);

    private static UpdateUserDto Update(UserDto user, string? name = null, string? email = null, string? role = null, int? manager = -1, bool? active = null, string? department = "keep") =>
        new(
            name ?? user.FullName,
            email ?? user.Email,
            role ?? user.Role,
            department == "keep" ? user.Department : department,
            manager == -1 ? user.ReportingManagerId : manager,
            active ?? user.IsActive);

    private static async Task<ConflictException> Conflict(Task task) => await Assert.ThrowsAsync<ConflictException>(() => task);

    [Fact]
    public async Task An_Admin_creates_a_user_with_role_department_manager_and_a_password_that_works()
    {
        var host = await CreateAsync();

        var created = await host.Service.CreateAsync(host.Admin, NewUser(manager: host.Meera), default);

        Assert.Equal(("Tess New", "tess.new@helpdesk.local", Roles.Requester, "Finance", true), (created.FullName, created.Email, created.Role, created.Department, created.IsActive));
        Assert.Equal((host.Meera, "Meera Manager"), (created.ReportingManagerId, created.ReportingManagerName));
        var stored = await host.Users.FindByEmailAsync("tess.new@helpdesk.local");
        Assert.True(await host.Users.CheckPasswordAsync(stored!, Password));
        Assert.NotEqual(Password, stored!.PasswordHash);
    }

    [Fact]
    public async Task A_first_password_is_only_for_the_first_sign_in()
    {
        var host = await CreateAsync();

        var created = await host.Service.CreateAsync(host.Admin, NewUser(), default);

        Assert.True(created.MustChangePassword);
        Assert.True((await host.Users.FindByEmailAsync("tess.new@helpdesk.local"))!.MustChangePassword);
        Assert.False((await host.Service.GetAsync(host.Ravi, default)).MustChangePassword);
    }

    [Fact]
    public async Task A_duplicate_email_is_a_conflict_naming_the_email_field_whatever_its_case()
    {
        var host = await CreateAsync();

        var error = await Conflict(host.Service.CreateAsync(host.Admin, NewUser("RAVI@helpdesk.local"), default));

        Assert.Equal("email", error.Field);
        Assert.Equal("Another user already has this email address.", error.Message);
    }

    [Fact]
    public async Task A_manager_must_exist_and_be_active()
    {
        var host = await CreateAsync();
        var gone = await host.AddAsync("Gone Person", Roles.Requester, active: false);

        var unknown = await Assert.ThrowsAsync<ValidationException>(() => host.Service.CreateAsync(host.Admin, NewUser(manager: 9999), default));
        var inactive = await Assert.ThrowsAsync<ValidationException>(() => host.Service.CreateAsync(host.Admin, NewUser(manager: gone), default));

        Assert.Equal("reportingManagerId", unknown.Errors.Single().PropertyName);
        Assert.Equal("Choose an active user as the reporting manager.", inactive.Errors.Single().ErrorMessage);
    }

    [Fact]
    public async Task An_edit_changes_the_fields_and_signs_in_with_the_new_email()
    {
        var host = await CreateAsync();
        var ravi = await host.Service.GetAsync(host.Ravi, default);

        var updated = await host.Service.UpdateAsync(host.Admin, host.Ravi, Update(ravi, name: "Ravi Kumar", email: "ravi.kumar@helpdesk.local", department: "Sales", manager: host.Admin), default);

        Assert.Equal(("Ravi Kumar", "ravi.kumar@helpdesk.local", "Sales", "Asha Admin"), (updated.FullName, updated.Email, updated.Department, updated.ReportingManagerName));
        Assert.Null(await host.Users.FindByEmailAsync("ravi@helpdesk.local"));
        var stored = await host.Users.FindByEmailAsync("RAVI.KUMAR@helpdesk.local");
        Assert.True(await host.Users.CheckPasswordAsync(stored!, Password));
        Assert.Equal("ravi.kumar@helpdesk.local", stored!.UserName);
    }

    [Fact]
    public async Task Taking_another_persons_email_in_an_edit_is_a_conflict()
    {
        var host = await CreateAsync();
        var ravi = await host.Service.GetAsync(host.Ravi, default);

        var error = await Conflict(host.Service.UpdateAsync(host.Admin, host.Ravi, Update(ravi, email: "meera@helpdesk.local"), default));

        Assert.Equal("email", error.Field);
    }

    [Fact]
    public async Task Keeping_ones_own_email_is_not_a_conflict()
    {
        var host = await CreateAsync();
        var ravi = await host.Service.GetAsync(host.Ravi, default);

        var updated = await host.Service.UpdateAsync(host.Admin, host.Ravi, Update(ravi, name: "Ravi R"), default);

        Assert.Equal("Ravi R", updated.FullName);
    }

    [Fact]
    public async Task A_role_can_be_changed_and_the_user_has_exactly_one_role_afterwards()
    {
        var host = await CreateAsync();
        var ravi = await host.Service.GetAsync(host.Ravi, default);

        var updated = await host.Service.UpdateAsync(host.Admin, host.Ravi, Update(ravi, role: Roles.Assignee), default);

        Assert.Equal(Roles.Assignee, updated.Role);
        Assert.Equal([Roles.Assignee], await host.Users.GetRolesAsync((await host.Users.FindByIdAsync(host.Ravi.ToString()))!));
    }

    [Fact]
    public async Task Nobody_can_be_their_own_manager_and_a_loop_of_managers_is_refused()
    {
        var host = await CreateAsync();
        var meera = await host.Service.GetAsync(host.Meera, default);

        var self = await Assert.ThrowsAsync<ValidationException>(() => host.Service.UpdateAsync(host.Admin, host.Meera, Update(meera, manager: host.Meera), default));
        Assert.Equal("A user cannot be their own reporting manager.", self.Errors.Single().ErrorMessage);

        // Ravi reports to Meera, so Meera reporting to Ravi would close a circle.
        var loop = await Assert.ThrowsAsync<ValidationException>(() => host.Service.UpdateAsync(host.Admin, host.Meera, Update(meera, manager: host.Ravi), default));
        Assert.Equal("That would make a loop of reporting managers.", loop.Errors.Single().ErrorMessage);
    }

    [Fact]
    public async Task An_unrelated_edit_is_not_blocked_by_an_old_manager_loop_in_the_data()
    {
        var host = await CreateAsync();
        var admin = await Users(host, host.Admin);
        admin.ReportingManagerId = host.Meera;
        await host.Users.UpdateAsync(admin);
        var meera = await Users(host, host.Meera);
        meera.ReportingManagerId = host.Admin;
        await host.Users.UpdateAsync(meera);
        var current = await host.Service.GetAsync(host.Admin, default);

        var updated = await host.Service.UpdateAsync(host.Admin, host.Admin, Update(current, department: "IT Operations"), default);

        Assert.Equal("IT Operations", updated.Department);
    }

    private static async Task<ApplicationUser> Users(Host host, int id) => (await host.Users.FindByIdAsync(id.ToString()))!;

    [Fact]
    public async Task A_deactivated_user_cannot_sign_in_but_their_history_stays()
    {
        var host = await CreateAsync();
        await host.OpenRequestForAsync(host.Sam);
        var ravi = await host.Service.GetAsync(host.Ravi, default);

        var updated = await host.Service.UpdateAsync(host.Admin, host.Ravi, Update(ravi, active: false), default);

        Assert.False(updated.IsActive);
        Assert.False((await Users(host, host.Ravi)).IsActive);
        Assert.Equal(1, await host.Db.Requests.CountAsync(request => request.RequesterId == host.Ravi));
        Assert.NotNull(await host.Users.FindByIdAsync(host.Ravi.ToString()));
    }

    [Fact]
    public async Task A_user_can_be_reactivated()
    {
        var host = await CreateAsync();
        var inactive = await host.AddAsync("Old Hand", Roles.Requester, active: false);
        var current = await host.Service.GetAsync(inactive, default);

        var updated = await host.Service.UpdateAsync(host.Admin, inactive, Update(current, active: true), default);

        Assert.True(updated.IsActive);
        Assert.Contains((await host.Service.GetAuditAsync(inactive, default)), entry => entry.Action == AuditActions.UserReactivated);
    }

    [Fact]
    public async Task An_Admin_cannot_deactivate_or_demote_themselves()
    {
        var host = await CreateAsync();
        await host.AddAsync("Second Admin", Roles.Admin);
        var self = await host.Service.GetAsync(host.Admin, default);

        var deactivate = await Conflict(host.Service.UpdateAsync(host.Admin, host.Admin, Update(self, active: false), default));
        var demote = await Conflict(host.Service.UpdateAsync(host.Admin, host.Admin, Update(self, role: Roles.Requester), default));

        Assert.Equal("You cannot deactivate your own account.", deactivate.Message);
        Assert.Equal("You cannot change your own role.", demote.Message);
    }

    [Fact]
    public async Task The_last_active_Admin_cannot_be_deactivated_or_demoted_by_someone_else()
    {
        var host = await CreateAsync();
        var other = await host.AddAsync("Other Admin", Roles.Admin);
        var current = await host.Service.GetAsync(host.Admin, default);
        // The only other Admin deactivates the first one while they are the last active Admin: allowed only while two exist.
        await host.Service.UpdateAsync(other, host.Admin, Update(current, active: false), default);
        var otherDto = await host.Service.GetAsync(other, default);

        var error = await Conflict(host.Service.UpdateAsync(host.Admin, other, Update(otherDto, role: Roles.Requester), default));

        Assert.Equal("There must always be at least one active Admin.", error.Message);
    }

    [Fact]
    public async Task An_Assignee_with_open_requests_cannot_be_deactivated_or_moved_to_another_role()
    {
        var host = await CreateAsync();
        await host.OpenRequestForAsync(host.Sam);
        var sam = await host.Service.GetAsync(host.Sam, default);

        var deactivate = await Conflict(host.Service.UpdateAsync(host.Admin, host.Sam, Update(sam, active: false), default));
        var demote = await Conflict(host.Service.UpdateAsync(host.Admin, host.Sam, Update(sam, role: Roles.Requester), default));

        Assert.Equal("You cannot deactivate Sam Assignee yet: they still have 1 open request. Reassign them first.", deactivate.Message);
        Assert.Contains("change the role of Sam Assignee", demote.Message);
        Assert.True((await host.Service.GetAsync(host.Sam, default)).IsActive);
    }

    [Fact]
    public async Task Someone_with_an_approval_waiting_for_their_decision_cannot_be_deactivated()
    {
        var host = await CreateAsync();
        await host.PendingApprovalFor(host.Meera);
        var meera = await host.Service.GetAsync(host.Meera, default);

        var error = await Conflict(host.Service.UpdateAsync(host.Admin, host.Meera, Update(meera, active: false), default));

        Assert.Equal("You cannot deactivate Meera Manager yet: 1 approval is waiting for their decision.", error.Message);
    }

    [Fact]
    public async Task Unlocking_lets_the_account_in_at_once_and_clears_the_failed_count()
    {
        var host = await CreateAsync();
        var user = await Users(host, host.Ravi);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await host.Users.AccessFailedAsync(user);
        }

        var locked = await host.Service.GetAsync(host.Ravi, default);
        Assert.True(locked.IsLocked);
        Assert.Equal((5, 5), (locked.FailedAttempts, locked.MaxFailedAttempts));

        var unlocked = await host.Service.UnlockAsync(host.Admin, host.Ravi, default);

        Assert.False(unlocked.IsLocked);
        Assert.Equal(0, unlocked.FailedAttempts);
        Assert.False(await host.Users.IsLockedOutAsync((await Users(host, host.Ravi))));
    }

    [Fact]
    public async Task Setting_a_password_stores_it_hashed_unlocks_the_account_and_never_records_it()
    {
        var host = await CreateAsync();
        var user = await Users(host, host.Ravi);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await host.Users.AccessFailedAsync(user);
        }

        const string fresh = "Temp_Pass_9#";
        var result = await host.Service.SetPasswordAsync(host.Admin, host.Ravi, new SetPasswordDto(fresh), default);

        var stored = await Users(host, host.Ravi);
        Assert.False(result.IsLocked);
        Assert.True(await host.Users.CheckPasswordAsync(stored, fresh));
        Assert.False(await host.Users.CheckPasswordAsync(stored, Password));
        Assert.DoesNotContain(fresh, stored.PasswordHash);
        var entries = await host.Service.GetAuditAsync(host.Ravi, default);
        Assert.All(entries, entry => Assert.DoesNotContain(fresh, entry.Detail ?? string.Empty));
        Assert.Contains(entries, entry => entry.Action == AuditActions.PasswordSet);
    }

    [Fact]
    public async Task A_temporary_password_has_to_be_replaced_at_the_next_sign_in_and_ends_the_open_sessions()
    {
        var host = await CreateAsync();
        var stampBefore = (await Users(host, host.Ravi)).SecurityStamp;

        var result = await host.Service.SetPasswordAsync(host.Admin, host.Ravi, new SetPasswordDto("Temp_Pass_9#"), default);

        var stored = await Users(host, host.Ravi);
        Assert.True(result.MustChangePassword);
        Assert.True(stored.MustChangePassword);
        Assert.NotEqual(stampBefore, stored.SecurityStamp);
        var entries = await host.Service.GetAuditAsync(host.Ravi, default);
        Assert.Contains(entries, entry => entry.Action == AuditActions.PasswordSet && entry.Detail!.Contains("choose their own", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_weak_password_is_refused_and_the_old_one_still_works()
    {
        var host = await CreateAsync();

        await Assert.ThrowsAsync<ValidationException>(() => host.Service.SetPasswordAsync(host.Admin, host.Ravi, new SetPasswordDto("password"), default));

        Assert.True(await host.Users.CheckPasswordAsync(await Users(host, host.Ravi), Password));
    }

    [Fact]
    public async Task Every_admin_action_is_recorded_with_the_Admin_and_the_time()
    {
        var host = await CreateAsync();
        var created = await host.Service.CreateAsync(host.Admin, NewUser(), default);
        host.Clock.Advance(TimeSpan.FromMinutes(5));
        await host.Service.UpdateAsync(host.Admin, created.Id, Update(created, role: Roles.Assignee, department: "IT"), default);
        host.Clock.Advance(TimeSpan.FromMinutes(5));
        await host.Service.UnlockAsync(host.Admin, created.Id, default);

        var entries = await host.Service.GetAuditAsync(created.Id, default);

        Assert.Equal([AuditActions.UserUnlocked, AuditActions.UserUpdated, AuditActions.UserCreated], entries.Select(entry => entry.Action));
        Assert.All(entries, entry => Assert.Equal("Asha Admin", entry.ActorName));
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 9, 10, 0, TimeSpan.Zero), entries[0].CreatedAt);
        Assert.Equal("Changed department Finance to IT; role Requester to Assignee.", entries[1].Detail);
    }

    [Fact]
    public async Task The_list_filters_by_role_status_lock_and_search_and_pages()
    {
        var host = await CreateAsync();
        await host.AddAsync("Zed Dormant", Roles.Requester, active: false);
        var locked = await Users(host, host.Ravi);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await host.Users.AccessFailedAsync(locked);
        }

        var all = await host.Service.ListAsync(new UserListQuery(), default);
        var assignees = await host.Service.ListAsync(new UserListQuery { Role = Roles.Assignee }, default);
        var inactive = await host.Service.ListAsync(new UserListQuery { IsActive = false }, default);
        var lockedOnly = await host.Service.ListAsync(new UserListQuery { IsLocked = true }, default);
        var search = await host.Service.ListAsync(new UserListQuery { Search = "meera" }, default);
        var second = await host.Service.ListAsync(new UserListQuery { Page = 2, PageSize = 10 }, default);

        Assert.Equal(5, all.TotalCount);
        Assert.Equal(["Asha Admin", "Meera Manager", "Ravi Requester", "Sam Assignee", "Zed Dormant"], all.Items.Select(item => item.FullName));
        Assert.Equal(["Sam Assignee"], assignees.Items.Select(item => item.FullName));
        Assert.Equal(["Zed Dormant"], inactive.Items.Select(item => item.FullName));
        Assert.Equal(["Ravi Requester"], lockedOnly.Items.Select(item => item.FullName));
        Assert.Equal(["Meera Manager"], search.Items.Select(item => item.FullName));
        Assert.Empty(second.Items);
        Assert.Equal(5, second.TotalCount);
    }

    [Fact]
    public async Task The_summary_counts_roles_status_and_locked_accounts()
    {
        var host = await CreateAsync();
        await host.AddAsync("Zed Dormant", Roles.Requester, active: false);
        var locked = await Users(host, host.Ravi);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await host.Users.AccessFailedAsync(locked);
        }

        var summary = await host.Service.GetSummaryAsync(default);

        Assert.Equal(new UserSummaryDto(5, 4, 1, 1, 1, 1, 3), summary);
    }

    [Fact]
    public async Task The_manager_options_list_only_active_people()
    {
        var host = await CreateAsync();
        await host.AddAsync("Zed Dormant", Roles.Requester, active: false);

        var options = await host.Service.GetOptionsAsync(default);

        Assert.DoesNotContain(options, option => option.FullName == "Zed Dormant");
        Assert.Equal(4, options.Count);
    }

    [Fact]
    public async Task An_unknown_user_is_not_found_for_every_action()
    {
        var host = await CreateAsync();
        var ravi = await host.Service.GetAsync(host.Ravi, default);

        await Assert.ThrowsAsync<NotFoundException>(() => host.Service.GetAsync(9999, default));
        await Assert.ThrowsAsync<NotFoundException>(() => host.Service.UpdateAsync(host.Admin, 9999, Update(ravi), default));
        await Assert.ThrowsAsync<NotFoundException>(() => host.Service.UnlockAsync(host.Admin, 9999, default));
        await Assert.ThrowsAsync<NotFoundException>(() => host.Service.SetPasswordAsync(host.Admin, 9999, new SetPasswordDto(Password), default));
        await Assert.ThrowsAsync<NotFoundException>(() => host.Service.GetAuditAsync(9999, default));
    }

    public class Validation
    {
        private static readonly CreateUserDtoValidator Create = new();

        private static CreateUserDto Valid() => new("Tess New", "tess@helpdesk.local", Roles.Assignee, "Finance", null, "Test_Pass_1!");

        [Fact]
        public void A_complete_user_is_valid() => Create.TestValidate(Valid()).ShouldNotHaveAnyValidationErrors();

        [Theory]
        [InlineData("short1!", "Password must be at least 8 characters.")]
        [InlineData("alllowercase1!", "Password needs an upper case letter.")]
        [InlineData("ALLUPPERCASE1!", "Password needs a lower case letter.")]
        [InlineData("NoDigitsHere!", "Password needs a digit.")]
        [InlineData("NoSymbol123x", "Password needs a symbol.")]
        public void The_password_rule_names_what_is_missing(string password, string message) =>
            Create.TestValidate(Valid() with { Password = password }).ShouldHaveValidationErrorFor(dto => dto.Password).WithErrorMessage(message);

        [Theory]
        [InlineData("")]
        [InlineData("not-an-email")]
        public void A_bad_email_is_refused(string email) =>
            Create.TestValidate(Valid() with { Email = email }).ShouldHaveValidationErrorFor(dto => dto.Email);

        [Fact]
        public void An_unknown_role_is_refused() =>
            Create.TestValidate(Valid() with { Role = "Manager" }).ShouldHaveValidationErrorFor(dto => dto.Role).WithErrorMessage("Role must be Requester, Assignee or Admin.");

        [Fact]
        public void A_blank_or_one_letter_name_is_refused()
        {
            Create.TestValidate(Valid() with { FullName = "  " }).ShouldHaveValidationErrorFor(dto => dto.FullName);
            Create.TestValidate(Valid() with { FullName = "A" }).ShouldHaveValidationErrorFor(dto => dto.FullName);
        }

        [Fact]
        public void A_long_department_is_refused() =>
            Create.TestValidate(Valid() with { Department = new string('d', 101) }).ShouldHaveValidationErrorFor(dto => dto.Department);

        [Fact]
        public void An_update_needs_no_password_but_the_same_other_rules()
        {
            var update = new UpdateUserDtoValidator();

            update.TestValidate(new UpdateUserDto("Tess New", "tess@helpdesk.local", Roles.Admin, null, null, true)).ShouldNotHaveAnyValidationErrors();
            update.TestValidate(new UpdateUserDto("Tess New", "tess@helpdesk.local", "Boss", null, null, true)).ShouldHaveValidationErrorFor(dto => dto.Role);
        }

        [Fact]
        public void The_list_query_limits_paging_and_role()
        {
            var validator = new UserListQueryValidator();

            validator.TestValidate(new UserListQuery { PageSize = 7 }).ShouldHaveValidationErrorFor(query => query.PageSize);
            validator.TestValidate(new UserListQuery { Page = 0 }).ShouldHaveValidationErrorFor(query => query.Page);
            validator.TestValidate(new UserListQuery { Role = "Boss" }).ShouldHaveValidationErrorFor(query => query.Role);
            validator.TestValidate(new UserListQuery { Role = Roles.Admin, PageSize = 25 }).ShouldNotHaveAnyValidationErrors();
        }

        [Fact]
        public void A_new_password_is_checked_with_the_same_rule() =>
            new SetPasswordDtoValidator().TestValidate(new SetPasswordDto("weak")).ShouldHaveValidationErrorFor(dto => dto.NewPassword);
    }
}
