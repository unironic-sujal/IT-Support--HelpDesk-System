using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HelpDesk.Api.Controllers;

[ApiController]
[Route("api/admin/routing")]
[Authorize(Roles = Roles.Admin)]
public sealed class AdminRoutingController(IRoutingService routing) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<RoutingDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<RoutingDto>> Get(CancellationToken cancellationToken) =>
        Ok(await routing.GetAsync(cancellationToken));

    [HttpPut]
    [ProducesResponseType<RoutingDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<RoutingDto>> Save([FromBody] SaveRoutingDto dto, CancellationToken cancellationToken) =>
        Ok(await routing.SaveAsync(dto, cancellationToken));
}
