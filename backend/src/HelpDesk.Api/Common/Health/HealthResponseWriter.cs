using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace HelpDesk.Api.Common.Health;

public static class HealthResponseWriter
{
    public static Task WriteAsync(HttpContext context, HealthReport report)
    {
        var configuration = context.RequestServices.GetRequiredService<IConfiguration>();
        var clock = context.RequestServices.GetRequiredService<TimeProvider>();

        var payload = new
        {
            status = report.Status.ToString(),
            buildNumber = configuration["Build:Number"] ?? "local",
            checkedAtUtc = clock.GetUtcNow(),
            totalDurationMs = (long)report.TotalDuration.TotalMilliseconds,
            checks = report.Entries.Select(entry => new
            {
                name = entry.Key,
                status = entry.Value.Status.ToString(),
                durationMs = (long)entry.Value.Duration.TotalMilliseconds,
            }),
        };

        return context.Response.WriteAsJsonAsync(payload);
    }
}
