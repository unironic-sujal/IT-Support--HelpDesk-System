using HelpDesk.Api.Common.Dev;
using HelpDesk.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HelpDesk.Api.Controllers;

[ApiController]
[AllowAnonymous]
[TestEndpointsOnly]
[Route("api/test")]
public sealed class TestController(ITestResetService reset) : ControllerBase
{
    [HttpPost("reset")]
    public async Task<IActionResult> Reset(CancellationToken cancellationToken)
    {
        await reset.ResetAsync(cancellationToken);
        return NoContent();
    }
}
