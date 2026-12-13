using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HelpDesk.Api.Controllers;

/// <summary>The audit log of what Admins changed. Admin only: anyone else gets 403.</summary>
[ApiController]
[Route("api/admin/audit")]
[Authorize(Roles = Roles.Admin)]
public sealed class AdminAuditController(IAuditLogService audit) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResult<AuditLogEntryDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<AuditLogEntryDto>>> List([FromQuery] AuditLogQuery query, CancellationToken cancellationToken) =>
        Ok(await audit.ListAsync(query, cancellationToken));

    /// <summary>The same filters as the list, without paging: a CSV file of every matching line (at most 5,000).</summary>
    [HttpGet("export")]
    [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(FileContentResult))]
    public async Task<IActionResult> Export([FromQuery] AuditLogQuery query, CancellationToken cancellationToken)
    {
        var export = await audit.ExportAsync(query, cancellationToken);
        Response.Headers["X-Export-Rows"] = export.RowCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Response.Headers["X-Export-Truncated"] = export.Truncated ? "true" : "false";
        return File(export.Content, "text/csv; charset=utf-8", export.FileName);
    }
}
