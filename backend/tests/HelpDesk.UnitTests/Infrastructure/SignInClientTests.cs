using System.Net;
using HelpDesk.Api.Infrastructure.Auth;
using HelpDesk.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;

namespace HelpDesk.UnitTests.Infrastructure;

public class SignInClientTests
{
    [Theory]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36", "Chrome on Windows")]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36 Edg/140.0.0.0", "Edge on Windows")]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36 OPR/120.0.0.0", "Opera on Windows")]
    [InlineData("Mozilla/5.0 (X11; Linux x86_64; rv:140.0) Gecko/20100101 Firefox/140.0", "Firefox on Linux")]
    [InlineData("Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Safari/605.1.15", "Safari on macOS")]
    [InlineData("Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Mobile/15E148 Safari/604.1", "Safari on iPhone")]
    [InlineData("Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) CriOS/140.0.0.0 Mobile/15E148 Safari/604.1", "Chrome on iPhone")]
    [InlineData("Mozilla/5.0 (Linux; Android 15; SM-S921B) AppleWebKit/537.36 (KHTML, like Gecko) SamsungBrowser/28.0 Chrome/130.0.0.0 Mobile Safari/537.36", "Samsung Internet on Android")]
    [InlineData("curl/8.9.1", "Not a browser")]
    [InlineData("<script>alert(1)</script>", "Not a browser")]
    [InlineData("", "Unknown")]
    [InlineData(null, "Unknown")]
    public void The_device_is_a_few_known_words_and_never_the_header_itself(string? userAgent, string expected) =>
        Assert.Equal(expected, DeviceName.From(userAgent));

    [Theory]
    [InlineData("203.0.113.7", "203.0.113.7")]
    [InlineData("::ffff:203.0.113.7", "203.0.113.7")]
    [InlineData("2001:db8::1", "2001:db8::1")]
    public void The_address_is_the_one_of_the_connection_in_its_usual_form(string connection, string expected)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(connection);
        context.Request.Headers.UserAgent = "curl/8.9.1";

        Assert.Equal(new SignInClient(expected, "Not a browser"), SignInClient.From(context));
    }

    [Fact]
    public async Task Old_lines_are_deleted_at_start_and_every_day_also_after_a_round_that_failed()
    {
        var calls = 0;
        var history = new Mock<ISignInHistoryService>();
        history
            .Setup(item => item.DeleteOldAsync(It.IsAny<CancellationToken>()))
            .Returns(() => Interlocked.Increment(ref calls) == 1 ? throw new InvalidOperationException("database down") : Task.FromResult(0));
        var services = new ServiceCollection().AddScoped(_ => history.Object).BuildServiceProvider();
        var clock = new FakeTimeProvider();
        var worker = new SignInHistoryCleanup(services.GetRequiredService<IServiceScopeFactory>(), clock, NullLogger<SignInHistoryCleanup>.Instance);

        await worker.StartAsync(default);
        await WaitForAsync(() => Volatile.Read(ref calls) == 1);
        clock.Advance(TimeSpan.FromDays(1));
        await WaitForAsync(() => Volatile.Read(ref calls) == 2);

        await worker.StopAsync(default);
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 200 && !condition(); attempt++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition(), "The worker did not do the expected work in time.");
    }
}
