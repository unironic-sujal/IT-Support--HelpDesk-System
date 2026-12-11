using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace HelpDesk.Api.Common.Validation;

/// <summary>
/// Sends model binding failures (a bad enum in the query string, malformed JSON) through the same
/// 400 problem details format as every other validation error.
/// </summary>
public static class ModelStateErrors
{
    public static IActionResult ToValidationException(ActionContext context)
    {
        var failures = context.ModelState
            .Where(entry => entry.Value?.ValidationState == ModelValidationState.Invalid)
            .SelectMany(entry => entry.Value!.Errors.Select(error => new ValidationFailure(CleanKey(entry.Key), Message(entry.Key, error))))
            .ToList();

        throw new ValidationException(failures.Count > 0 ? failures : [new ValidationFailure(string.Empty, "The request is not valid.")]);
    }

    private static string CleanKey(string key) => key.StartsWith("$.", StringComparison.Ordinal) ? key[2..] : key;

    private static string Message(string key, ModelError error) =>
        string.IsNullOrEmpty(error.ErrorMessage) || error.ErrorMessage.Contains("could not be converted", StringComparison.OrdinalIgnoreCase)
            ? $"{CleanKey(key)} is not valid."
            : error.ErrorMessage;
}
