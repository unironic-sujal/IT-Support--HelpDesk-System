using System.Net;
using HelpDesk.Api.Infrastructure.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace HelpDesk.UnitTests.Security;

/// <summary>Whose word the API takes for the address of a client. The sign-in limit counts by that address.</summary>
public class TrustedProxiesTests
{
    private static async Task<HttpContext> AfterAsync(string? trusted, string connection, string forwardedFor, string proto = "https")
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Security:TrustedProxies:0"] = trusted })
            .Build();
        var provider = new ServiceCollection().AddLogging().AddHelpDeskSecurity(configuration).BuildServiceProvider();
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(connection);
        context.Request.Scheme = "http";
        context.Request.Headers["X-Forwarded-For"] = forwardedFor;
        context.Request.Headers["X-Forwarded-Proto"] = proto;

        var middleware = new ForwardedHeadersMiddleware(
            _ => Task.CompletedTask, NullLoggerFactory.Instance, provider.GetRequiredService<IOptions<ForwardedHeadersOptions>>());
        await middleware.Invoke(context);
        return context;
    }

    [Theory]
    [InlineData("203.0.113.9, 172.30.0.2")]
    [InlineData("198.51.100.1, 203.0.113.9, 172.30.0.2")] // the first one is made up by the caller
    public async Task Behind_our_own_proxies_the_client_is_the_last_address_that_is_not_one_of_them(string forwardedFor)
    {
        var context = await AfterAsync("172.30.0.0/24", "::ffff:172.30.0.3", forwardedFor);

        Assert.Equal("203.0.113.9", context.Connection.RemoteIpAddress!.MapToIPv4().ToString());
    }

    [Fact]
    public async Task A_caller_that_is_not_a_trusted_proxy_cannot_choose_its_address_or_scheme()
    {
        var context = await AfterAsync("172.30.0.0/24", "203.0.113.50", "198.51.100.1");

        Assert.Equal("203.0.113.50", context.Connection.RemoteIpAddress!.ToString());
        Assert.Equal("http", context.Request.Scheme);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task Without_a_list_the_last_address_counts_as_before(string? trusted)
    {
        var context = await AfterAsync(trusted, "10.0.0.5", "198.51.100.1, 203.0.113.9");

        Assert.Equal("203.0.113.9", context.Connection.RemoteIpAddress!.ToString());
    }
}
