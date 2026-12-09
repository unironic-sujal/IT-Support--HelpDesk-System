using FluentValidation;
using FluentValidation.Results;
using HelpDesk.Api.Common.Dev;
using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HelpDesk.Api.Controllers;

[AllowAnonymous]
[ApiController]
[DevEndpointsOnly]
[Route("api/dev")]
public sealed class DevErrorsController : ControllerBase
{
    [HttpGet("errors/{status:int}")]
    public IActionResult Raise(int status) => status switch
    {
        400 => throw new ValidationException([new ValidationFailure("Name", "Name is required.")]),
        403 => throw new ForbiddenException("You are not allowed to do this."),
        404 => throw new NotFoundException("The requested item was not found."),
        409 => throw new ConflictException("The item was changed by someone else."),
        500 => throw new InvalidOperationException("Deliberate test failure."),
        _ => BadRequest("Use 400, 403, 404, 409 or 500."),
    };

    [HttpPost("validate-demo")]
    public IActionResult ValidateDemo([FromBody] ValidateDemoRequest request) => Ok(request);
}
