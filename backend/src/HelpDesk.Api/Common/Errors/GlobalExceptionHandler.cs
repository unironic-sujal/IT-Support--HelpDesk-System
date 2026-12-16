using FluentValidation;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace HelpDesk.Api.Common.Errors;

public sealed class GlobalExceptionHandler(
    IProblemDetailsService problemDetailsService,
    ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            httpContext.Response.StatusCode = 499;
            return true;
        }

        var problem = exception switch
        {
            ValidationException validation => Create(
                StatusCodes.Status400BadRequest,
                "Validation failed",
                "One or more fields are invalid.",
                GroupErrors(validation)),
            UnauthorizedException unauthorized => Create(StatusCodes.Status401Unauthorized, "Unauthorized", unauthorized.Message),
            NotFoundException notFound => Create(StatusCodes.Status404NotFound, "Not found", notFound.Message),
            ConflictException conflict => Create(
                StatusCodes.Status409Conflict,
                "Conflict",
                conflict.Message,
                conflict.Field is null ? null : new Dictionary<string, string[]> { [ToCamelCase(conflict.Field)] = [conflict.Message] }),
            ForbiddenException forbidden => Create(StatusCodes.Status403Forbidden, "Forbidden", forbidden.Message),
            PasswordChangeRequiredException required => Create(
                StatusCodes.Status403Forbidden,
                "Password change required",
                required.Message,
                code: PasswordChangeRequiredException.Code),
            _ => Create(
                StatusCodes.Status500InternalServerError,
                "Server error",
                "An unexpected error occurred. Please try again later."),
        };

        if (problem.Status == StatusCodes.Status500InternalServerError)
        {
            logger.LogError(exception, "Unhandled exception for {Method} {Path}", httpContext.Request.Method, httpContext.Request.Path);
        }
        else
        {
            logger.LogInformation("Request failed with {StatusCode}: {Title}", problem.Status, problem.Title);
        }

        httpContext.Response.StatusCode = problem.Status!.Value;

        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem,
        });
    }

    private static ProblemDetails Create(int status, string title, string detail, IDictionary<string, string[]>? errors = null, string? code = null)
    {
        var problem = new ProblemDetails { Status = status, Title = title, Detail = detail };
        if (errors is not null)
        {
            problem.Extensions["errors"] = errors;
        }

        if (code is not null)
        {
            problem.Extensions["code"] = code;
        }

        return problem;
    }

    private static Dictionary<string, string[]> GroupErrors(ValidationException exception) =>
        exception.Errors
            .GroupBy(error => ToCamelCase(error.PropertyName))
            .ToDictionary(group => group.Key, group => group.Select(error => error.ErrorMessage).Distinct().ToArray());

    private static string ToCamelCase(string name) =>
        string.IsNullOrEmpty(name) ? name : char.ToLowerInvariant(name[0]) + name[1..];
}
