using HelpDesk.Api.Dtos;
using HelpDesk.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace HelpDesk.Api.Controllers;

/// <summary>The category name and description Requesters see when they raise a request (US-3.3 AC1).</summary>
[ApiController]
[Route("api/category")]
public sealed class CategoryController(ICatalogService catalog) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<CategoryInfoDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<CategoryInfoDto>> Get(CancellationToken cancellationToken) =>
        Ok(await catalog.GetCategoryAsync(cancellationToken));
}
