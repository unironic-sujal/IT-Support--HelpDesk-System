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
}
