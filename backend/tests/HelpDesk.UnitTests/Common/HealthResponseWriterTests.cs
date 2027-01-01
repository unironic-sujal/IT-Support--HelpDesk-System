using System.Text.Json;
using HelpDesk.Api.Common.Health;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Xunit;

namespace HelpDesk.UnitTests.Common;

public class HealthResponseWriterTests
{
    [Fact]
    public async Task Anyone_learns_whether_the_API_works_and_nothing_about_its_parts_or_build()
    {
        var context = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddSingleton(TimeProvider.System).BuildServiceProvider(),
        };
        context.Response.Body = new MemoryStream();
        var entries = new Dictionary<string, HealthReportEntry>
        {
            ["database"] = new(HealthStatus.Unhealthy, "Login failed for user 'sa'", TimeSpan.FromMilliseconds(3), new InvalidOperationException("secret"), null),
        };

        await HealthResponseWriter.WriteAsync(context, new HealthReport(entries, TimeSpan.FromMilliseconds(5)));

        context.Response.Body.Position = 0;
        using var json = await JsonDocument.ParseAsync(context.Response.Body);
        Assert.Equal("Unhealthy", json.RootElement.GetProperty("status").GetString());
        Assert.Equal(["status", "checkedAtUtc"], json.RootElement.EnumerateObject().Select(property => property.Name));
    }
}
