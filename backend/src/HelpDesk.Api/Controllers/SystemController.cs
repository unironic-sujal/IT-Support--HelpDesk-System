using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HelpDesk.Api.Controllers;

[Authorize(Roles = Roles.Admin)]
[ApiController]
[Route("api/system")]
public sealed class SystemController(ISystemInfoService systemInfo) : ControllerBase
{
    [HttpGet("info")]
    [ProducesResponseType<SystemInfoDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<SystemInfoDto>> GetInfo(CancellationToken cancellationToken) =>
        Ok(await systemInfo.GetInfoAsync(cancellationToken));
}
