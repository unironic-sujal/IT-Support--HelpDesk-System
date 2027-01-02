using Xunit;

namespace HelpDesk.UnitTests.Security;

/// <summary>
/// Every API endpoint and who may call it, written down and reviewed. Adding an endpoint, or changing who may call one,
/// fails this test until the list below is updated on purpose. That update is the moment to ask whether the role is right
/// and whether the service also checks who owns the data (a signed-in endpoint decides by role and ownership in its service,
/// and the Playwright permission matrix checks those answers).
/// </summary>
public class EndpointAccessTests
{
    private static readonly string[] Reviewed =
    [
        "DELETE /api/admin/catalog/sub-categories/{id:int} => role Admin",
        "DELETE /api/requests/{requestId:int}/attachments/{attachmentId:int} => signed-in",
        "GET /api/admin/audit => role Admin",
        "GET /api/admin/audit/export => role Admin",
        "GET /api/admin/catalog/audit => role Admin",
        "GET /api/admin/catalog/category => role Admin",
        "GET /api/admin/catalog/sub-categories => role Admin",
        "GET /api/admin/reports/dashboard => role Admin",
        "GET /api/admin/reports/digest => role Admin",
        "GET /api/admin/reports/volumes => role Admin",
        "GET /api/admin/routing => role Admin",
        "GET /api/admin/sign-ins => role Admin",
        "GET /api/admin/sign-ins/export => role Admin",
        "GET /api/admin/users => role Admin",
        "GET /api/admin/users/options => role Admin",
        "GET /api/admin/users/summary => role Admin",
        "GET /api/admin/users/{id:int} => role Admin",
        "GET /api/admin/users/{id:int}/audit => role Admin",
        "GET /api/ai/admin-assistant/attention => role Admin",
        "GET /api/ai/features => signed-in",
        "GET /api/approvals/pending => signed-in",
        "GET /api/approvals/summary => signed-in",
        "GET /api/attachments/rules => signed-in",
        "GET /api/auth/me => signed-in",
        "GET /api/notifications => signed-in",
        "GET /api/notifications/unread-count => signed-in",
        "GET /api/category => signed-in",
        "GET /api/dev/errors/{status:int} => anonymous [dev only]",
        "GET /api/requests/all => role Admin",
        "GET /api/requests/all/summary => role Admin",
        "GET /api/requests/assigned => role Assignee",
        "GET /api/requests/assigned/summary => role Assignee",
        "GET /api/requests/mine => role Requester",
        "GET /api/requests/mine/summary => role Requester",
        "GET /api/requests/{id:int} => signed-in",
        "GET /api/requests/{id:int}/assignee-suggestions => signed-in",
        "GET /api/requests/{id:int}/catch-up => signed-in",
        "GET /api/requests/{id:int}/comments => signed-in",
        "GET /api/requests/{id:int}/history => signed-in",
        "GET /api/requests/{id:int}/priority-suggestion => signed-in",
        "GET /api/requests/{requestId:int}/attachments => signed-in",
        "GET /api/requests/{requestId:int}/attachments/{attachmentId:int} => signed-in",
        "GET /api/subcategories => signed-in",
        "GET /api/subcategories/filter-options => signed-in",
        "GET /api/system/info => role Admin",
        "POST /api/admin/catalog/sub-categories => role Admin",
        "POST /api/admin/users => role Admin",
        "POST /api/admin/users/{id:int}/password => role Admin",
        "POST /api/admin/users/{id:int}/unlock => role Admin",
        "POST /api/ai/admin-assistant => role Admin",
        "POST /api/ai/assistant => role Assignee",
        "POST /api/ai/check-reason => signed-in",
        "POST /api/ai/intake => role Requester",
        "POST /api/ai/requester-assistant => role Requester",
        "POST /api/auth/change-password => signed-in",
        "POST /api/auth/forgot-password => anonymous",
        "POST /api/auth/login => anonymous",
        "POST /api/auth/logout => signed-in",
        "POST /api/auth/reset-password => anonymous",
        "POST /api/dev/ai-check => anonymous [dev only]",
        "POST /api/dev/ai-summary => anonymous [dev only]",
        "POST /api/dev/test-email => anonymous [dev only]",
        "POST /api/dev/validate-demo => anonymous [dev only]",
        "POST /api/notifications/read-all => signed-in",
        "POST /api/notifications/{id:long}/read => signed-in",
        "POST /api/requests => role Requester",
        "POST /api/requests/{id:int}/approve => signed-in",
        "POST /api/requests/{id:int}/assign => signed-in",
        "POST /api/requests/{id:int}/comments => signed-in",
        "POST /api/requests/{id:int}/priority => signed-in",
        "POST /api/requests/{id:int}/reassign-ask => signed-in",
        "POST /api/requests/{id:int}/reassign-ask/decline => signed-in",
        "POST /api/requests/{id:int}/reassign-ask/withdraw => signed-in",
        "POST /api/requests/{id:int}/reject => signed-in",
        "POST /api/requests/{id:int}/reopen => signed-in",
        "POST /api/requests/{id:int}/reply-draft => signed-in",
        "POST /api/requests/{id:int}/status => signed-in",
        "POST /api/requests/{requestId:int}/attachments => signed-in",
        "POST /api/test/reminders/run => anonymous [test only]",
        "POST /api/test/requests/{requestId:int}/backdate-approval => anonymous [test only]",
        "POST /api/test/requests/{requestId:int}/backdate-hold => anonymous [test only]",
        "POST /api/test/requests/{requestId:int}/backdate-sla => anonymous [test only]",
        "POST /api/test/reset => anonymous [test only]",
        "PUT /api/admin/catalog/category => role Admin",
        "PUT /api/admin/catalog/sub-categories/{id:int} => role Admin",
        "PUT /api/admin/routing => role Admin",
        "PUT /api/admin/users/{id:int} => role Admin",
        "PUT /api/requests/{id:int}/rating => signed-in",
    ];

    [Fact]
    public void The_endpoints_and_who_may_call_them_are_exactly_the_reviewed_list()
    {
        var actual = EndpointInventory.Describe();

        var added = actual.Except(Reviewed).ToList();
        var removed = Reviewed.Except(actual).ToList();
        Assert.True(
            added.Count == 0 && removed.Count == 0,
            $"Endpoints changed. New or changed:{Environment.NewLine}{string.Join(Environment.NewLine, added)}{Environment.NewLine}Gone or changed from:{Environment.NewLine}{string.Join(Environment.NewLine, removed)}");
    }

    [Fact]
    public void Only_sign_in_and_the_password_reset_are_open_to_anyone_on_every_deployment()
    {
        var open = EndpointInventory.Describe()
            .Where(line => line.EndsWith("=> anonymous", StringComparison.Ordinal))
            .ToList();

        Assert.Equal(
            ["POST /api/auth/forgot-password => anonymous", "POST /api/auth/login => anonymous", "POST /api/auth/reset-password => anonymous"],
            open.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Developer_and_test_helpers_are_the_only_other_anonymous_endpoints_and_both_are_switched_off_by_default()
    {
        var helpers = EndpointInventory.Describe()
            .Where(line => line.Contains("=> anonymous", StringComparison.Ordinal) && !line.EndsWith("=> anonymous", StringComparison.Ordinal))
            .ToList();

        Assert.NotEmpty(helpers);
        Assert.All(helpers, line => Assert.True(line.EndsWith("[dev only]", StringComparison.Ordinal) || line.EndsWith("[test only]", StringComparison.Ordinal), line));
        Assert.StartsWith("/api/dev", helpers.First(line => line.Contains("[dev only]", StringComparison.Ordinal)).Split(' ')[1]);
        Assert.All(helpers.Where(line => line.Contains("[test only]", StringComparison.Ordinal)), line => Assert.StartsWith("/api/test", line.Split(' ')[1]));
    }

    [Fact]
    public void Everything_under_admin_needs_the_Admin_role()
    {
        var admin = EndpointInventory.Describe().Where(line => line.Contains(" /api/admin/", StringComparison.Ordinal)).ToList();

        Assert.NotEmpty(admin);
        Assert.All(admin, line => Assert.EndsWith("=> role Admin", line));
    }
}
