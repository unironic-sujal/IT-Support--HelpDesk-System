using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HelpDesk.Api.Controllers;

/// <summary>The Admin's Dashboard and reports. Admin only: anyone else gets 403 (US-15.5 AC1).</summary>
[ApiController]
[Route("api/admin/reports")]
[Authorize(Roles = Roles.Admin)]
public sealed class AdminReportsController(IReportService reports) : ControllerBase
{
    [HttpGet("dashboard")]
    [ProducesResponseType<DashboardDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<DashboardDto>> GetDashboard(CancellationToken cancellationToken) =>
        Ok(await reports.GetDashboardAsync(cancellationToken));

    [HttpGet("volumes")]
    [ProducesResponseType<VolumeReportDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<VolumeReportDto>> GetVolumes([FromQuery] VolumeReportQuery query, CancellationToken cancellationToken) =>
        Ok(await reports.GetVolumesAsync(query, cancellationToken));
}
