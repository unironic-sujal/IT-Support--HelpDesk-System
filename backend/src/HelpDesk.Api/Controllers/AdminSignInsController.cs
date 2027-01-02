using System.Globalization;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HelpDesk.Api.Controllers;

/// <summary>The history of sign-ins, refused ones included. Admin only: anyone else gets 403.</summary>
[ApiController]
[Route("api/admin/sign-ins")]
[Authorize(Roles = Roles.Admin)]
public sealed class AdminSignInsController(ISignInHistoryService history) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResult<SignInEventDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<SignInEventDto>>> List([FromQuery] SignInHistoryQuery query, CancellationToken cancellationToken) =>
        Ok(await history.ListAsync(query, cancellationToken));

    /// <summary>The same filters as the list, without paging: a CSV file of every matching line (at most 5,000).</summary>
    [HttpGet("export")]
    [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(FileContentResult))]
    public async Task<IActionResult> Export([FromQuery] SignInHistoryQuery query, CancellationToken cancellationToken)
    {
        var export = await history.ExportAsync(query, cancellationToken);
        Response.Headers["X-Export-Rows"] = export.RowCount.ToString(CultureInfo.InvariantCulture);
        Response.Headers["X-Export-Truncated"] = export.Truncated ? "true" : "false";
        return File(export.Content, "text/csv; charset=utf-8", export.FileName);
    }
}
