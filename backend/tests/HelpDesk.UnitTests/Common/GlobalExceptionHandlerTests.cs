using System.Text.Json;
using FluentValidation;
using FluentValidation.Results;
using HelpDesk.Api.Common.Errors;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace HelpDesk.UnitTests.Common;

public class GlobalExceptionHandlerTests
{
    private static async Task<(int StatusCode, JsonElement Body)> HandleAsync(Exception exception)
    {
        var services = new ServiceCollection().AddLogging().AddProblemDetails().BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        context.Response.Body = new MemoryStream();
        var sut = new GlobalExceptionHandler(
            services.GetRequiredService<IProblemDetailsService>(),
            NullLogger<GlobalExceptionHandler>.Instance);

        var handled = await sut.TryHandleAsync(context, exception, CancellationToken.None);

        Assert.True(handled);
        context.Response.Body.Position = 0;
        using var document = await JsonDocument.ParseAsync(context.Response.Body);
        return (context.Response.StatusCode, document.RootElement.Clone());
    }

    [Fact]
    public async Task NotFoundException_becomes_404_problem_details()
    {
        var (status, body) = await HandleAsync(new NotFoundException("Request IT-000001 was not found."));

        Assert.Equal(404, status);
        Assert.Equal("Not found", body.GetProperty("title").GetString());
        Assert.Equal("Request IT-000001 was not found.", body.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task ValidationException_becomes_400_with_camel_case_field_errors()
    {
        var exception = new ValidationException([new ValidationFailure("Email", "Email is invalid.")]);

        var (status, body) = await HandleAsync(exception);

        Assert.Equal(400, status);
        Assert.Equal("Email is invalid.", body.GetProperty("errors").GetProperty("email")[0].GetString());
    }

    [Fact]
    public async Task PasswordChangeRequiredException_becomes_403_with_a_code_the_web_app_recognises()
    {
        var (status, body) = await HandleAsync(new PasswordChangeRequiredException());

        Assert.Equal(403, status);
        Assert.Equal("password_change_required", body.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Other_403_answers_carry_no_code()
    {
        var (status, body) = await HandleAsync(new ForbiddenException("No."));

        Assert.Equal(403, status);
        Assert.False(body.TryGetProperty("code", out _));
    }

    [Fact]
    public async Task Unknown_exception_becomes_500_without_leaking_the_message()
    {
        var (status, body) = await HandleAsync(new InvalidOperationException("secret detail"));

        Assert.Equal(500, status);
        Assert.DoesNotContain("secret", body.GetProperty("detail").GetString());
    }
}
