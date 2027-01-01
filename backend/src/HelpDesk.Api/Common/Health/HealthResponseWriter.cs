using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace HelpDesk.Api.Common.Health;

/// <summary>Anyone can ask, so it only says whether the API works. Admins find the build and the environment at /api/system/info.</summary>
public static class HealthResponseWriter
{
    public static Task WriteAsync(HttpContext context, HealthReport report)
    {
        var clock = context.RequestServices.GetRequiredService<TimeProvider>();

        var payload = new
        {
            status = report.Status.ToString(),
            checkedAtUtc = clock.GetUtcNow(),
        };

        return context.Response.WriteAsJsonAsync(payload);
    }
}
