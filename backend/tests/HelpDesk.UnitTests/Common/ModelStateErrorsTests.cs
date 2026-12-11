using FluentValidation;
using HelpDesk.Api.Common.Validation;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Routing;
using Xunit;

namespace HelpDesk.UnitTests.Common;

public class ModelStateErrorsTests
{
    private static ActionContext ContextWith(string key, string message)
    {
        var context = new ActionContext(new DefaultHttpContext(), new RouteData(), new ActionDescriptor());
        context.ModelState.AddModelError(key, message);
        return context;
    }

    [Fact]
    public void A_binding_failure_becomes_a_ValidationException_for_the_standard_400_format()
    {
        var exception = Assert.Throws<ValidationException>(() =>
            ModelStateErrors.ToValidationException(ContextWith("Status", "The value 'Bogus' is not valid for Status.")));

        var error = Assert.Single(exception.Errors);
        Assert.Equal("Status", error.PropertyName);
        Assert.Equal("The value 'Bogus' is not valid for Status.", error.ErrorMessage);
    }

    [Fact]
    public void A_json_path_prefix_is_removed_and_an_internal_conversion_message_is_replaced()
    {
        var exception = Assert.Throws<ValidationException>(() =>
            ModelStateErrors.ToValidationException(ContextWith("$.subCategoryId", "The JSON value could not be converted to System.Int32. Path: $.subCategoryId")));

        var error = Assert.Single(exception.Errors);
        Assert.Equal("subCategoryId", error.PropertyName);
        Assert.Equal("subCategoryId is not valid.", error.ErrorMessage);
    }
}
