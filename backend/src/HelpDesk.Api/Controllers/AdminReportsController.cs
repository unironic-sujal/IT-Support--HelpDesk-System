using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Auth;
using HelpDesk.Api.Infrastructure.Security;
using HelpDesk.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace HelpDesk.Api.Controllers;

/// <summary>The Admin's Dashboard and reports. Admin only: anyone else gets 403 (US-15.5 AC1).</summary>
[ApiController]
[Route("api/admin/reports")]
[Authorize(Roles = Roles.Admin)]
public sealed class AdminReportsController(IReportService reports, IDigestService digests, ICurrentUser currentUser) : ControllerBase
{
    [HttpGet("dashboard")]
    [ProducesResponseType<DashboardDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<DashboardDto>> GetDashboard(CancellationToken cancellationToken) =>
        Ok(await reports.GetDashboardAsync(cancellationToken));

    /// <summary>A written digest of the last 7 or 30 days. The AI reads numbers the help desk worked out; nothing is changed.</summary>
    [HttpGet("digest")]
    [EnableRateLimiting(SecurityServiceCollectionExtensions.AiRateLimitPolicy)]
    [ProducesResponseType<DigestDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<DigestDto>> GetDigest([FromQuery] DigestQuery query, CancellationToken cancellationToken) =>
        Ok(await digests.GetAsync(currentUser.Id, query.Days, cancellationToken));

    [HttpGet("volumes")]
    [ProducesResponseType<VolumeReportDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<VolumeReportDto>> GetVolumes([FromQuery] VolumeReportQuery query, CancellationToken cancellationToken) =>
        Ok(await reports.GetVolumesAsync(query, cancellationToken));
}
