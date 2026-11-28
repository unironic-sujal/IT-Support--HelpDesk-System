using FluentValidation;
using HelpDesk.Api.Common.Validation;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Validators;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HelpDesk.UnitTests.Common;

public class ValidationActionFilterTests
{
    private static ActionExecutingContext CreateContext(ValidateDemoRequest request)
    {
        var services = new ServiceCollection()
            .AddSingleton<IValidator<ValidateDemoRequest>, ValidateDemoRequestValidator>()
            .BuildServiceProvider();
        var actionContext = new ActionContext(
            new DefaultHttpContext { RequestServices = services },
            new RouteData(),
            new ActionDescriptor());

        return new ActionExecutingContext(
            actionContext,
            new List<IFilterMetadata>(),
            new Dictionary<string, object?> { ["request"] = request },
            new object());
    }

    private static ActionExecutionDelegate Next(ActionExecutingContext context, Action onCalled) => () =>
    {
        onCalled();
        return Task.FromResult(new ActionExecutedContext(context, new List<IFilterMetadata>(), new object()));
    };

    [Fact]
    public async Task Invalid_argument_throws_ValidationException_and_skips_the_action()
    {
        var context = CreateContext(new ValidateDemoRequest(string.Empty, "not-an-email"));
        var called = false;

        var exception = await Assert.ThrowsAsync<ValidationException>(() =>
            new ValidationActionFilter().OnActionExecutionAsync(context, Next(context, () => called = true)));

        Assert.Equal(2, exception.Errors.Count());
        Assert.False(called);
    }

    [Fact]
    public async Task Valid_argument_calls_the_action()
    {
        var context = CreateContext(new ValidateDemoRequest("Ravi", "ravi@helpdesk.local"));
        var called = false;

        await new ValidationActionFilter().OnActionExecutionAsync(context, Next(context, () => called = true));

        Assert.True(called);
    }
}
