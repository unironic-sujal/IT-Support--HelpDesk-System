using HelpDesk.Api.Common.Dev;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HelpDesk.UnitTests.Common;

public class TestEndpointsOnlyAttributeTests
{
    private static ResourceExecutingContext Run(string? flag, string query = "")
    {
        var values = new Dictionary<string, string?>();
        if (flag is not null)
        {
            values["Features:TestEndpoints"] = flag;
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection().AddSingleton<IConfiguration>(configuration).BuildServiceProvider();
        var httpContext = new DefaultHttpContext { RequestServices = services };
        httpContext.Request.QueryString = new QueryString(query);

        var context = new ResourceExecutingContext(
            new ActionContext(httpContext, new RouteData(), new ActionDescriptor()),
            new List<IFilterMetadata>(),
            new List<IValueProviderFactory>());

        new TestEndpointsOnlyAttribute().OnResourceExecuting(context);
        return context;
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("false")]
    public void The_endpoint_answers_404_unless_the_flag_is_true(string? flag)
    {
        Assert.IsType<NotFoundResult>(Run(flag).Result);
    }

    [Fact]
    public void The_endpoint_is_reachable_when_the_flag_is_true()
    {
        Assert.Null(Run("true").Result);
    }

    [Fact]
    public void A_request_cannot_switch_the_endpoint_on()
    {
        var context = Run("false", "?Features:TestEndpoints=true");

        Assert.IsType<NotFoundResult>(context.Result);
    }
}
