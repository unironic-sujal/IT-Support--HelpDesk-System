using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Auth;
using HelpDesk.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HelpDesk.Api.Controllers;

/// <summary>Category and sub-category management for Admins (US-3.2, US-3.3). Every other role gets 403.</summary>
[ApiController]
[Route("api/admin/catalog")]
[Authorize(Roles = Roles.Admin)]
public sealed class AdminCatalogController(ICatalogAdminService catalog, ICurrentUser currentUser) : ControllerBase
{
    [HttpGet("category")]
    [ProducesResponseType<CategoryDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<CategoryDto>> GetCategory(CancellationToken cancellationToken) =>
        Ok(await catalog.GetCategoryAsync(cancellationToken));

    [HttpPut("category")]
    [ProducesResponseType<CategoryDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<CategoryDto>> UpdateCategory([FromBody] UpdateCategoryDto dto, CancellationToken cancellationToken) =>
        Ok(await catalog.UpdateCategoryAsync(currentUser.Id, dto, cancellationToken));

    [HttpGet("sub-categories")]
    [ProducesResponseType<IReadOnlyList<AdminSubCategoryDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AdminSubCategoryDto>>> ListSubCategories(CancellationToken cancellationToken) =>
        Ok(await catalog.ListSubCategoriesAsync(cancellationToken));

    [HttpPost("sub-categories")]
    [ProducesResponseType<AdminSubCategoryDto>(StatusCodes.Status201Created)]
    public async Task<ActionResult<AdminSubCategoryDto>> CreateSubCategory([FromBody] SaveSubCategoryDto dto, CancellationToken cancellationToken)
    {
        var created = await catalog.CreateSubCategoryAsync(currentUser.Id, dto, cancellationToken);
        return CreatedAtAction(nameof(ListSubCategories), new { }, created);
    }

    [HttpPut("sub-categories/{id:int}")]
    [ProducesResponseType<AdminSubCategoryDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<AdminSubCategoryDto>> UpdateSubCategory(int id, [FromBody] SaveSubCategoryDto dto, CancellationToken cancellationToken) =>
        Ok(await catalog.UpdateSubCategoryAsync(currentUser.Id, id, dto, cancellationToken));

    [HttpDelete("sub-categories/{id:int}")]
    [ProducesResponseType<DeleteSubCategoryResultDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<DeleteSubCategoryResultDto>> DeleteSubCategory(int id, CancellationToken cancellationToken) =>
        Ok(await catalog.DeleteSubCategoryAsync(currentUser.Id, id, cancellationToken));

    [HttpGet("audit")]
    [ProducesResponseType<IReadOnlyList<CatalogAuditEntryDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<CatalogAuditEntryDto>>> GetAudit(CancellationToken cancellationToken) =>
        Ok(await catalog.GetAuditAsync(cancellationToken));
}
