using HelpDesk.Api.Dtos;
using HelpDesk.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace HelpDesk.Api.Controllers;

[ApiController]
[Route("api/subcategories")]
public sealed class SubCategoriesController(ICatalogService catalog) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<SubCategoryDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<SubCategoryDto>>> GetAll(CancellationToken cancellationToken) =>
        Ok(await catalog.GetSubCategoriesAsync(cancellationToken));

    /// <summary>Every sub-category, deactivated ones included, for the request list filters.</summary>
    [HttpGet("filter-options")]
    [ProducesResponseType<IReadOnlyList<SubCategoryFilterOptionDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<SubCategoryFilterOptionDto>>> GetFilterOptions(CancellationToken cancellationToken) =>
        Ok(await catalog.GetFilterOptionsAsync(cancellationToken));
}
