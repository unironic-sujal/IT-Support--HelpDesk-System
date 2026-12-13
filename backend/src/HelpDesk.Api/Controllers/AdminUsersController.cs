using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Auth;
using HelpDesk.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HelpDesk.Api.Controllers;

/// <summary>User management for Admins (US-2.1 to US-2.3). Every other role gets 403.</summary>
[ApiController]
[Route("api/admin/users")]
[Authorize(Roles = Roles.Admin)]
public sealed class AdminUsersController(IUserAdminService users, ICurrentUser currentUser) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResult<UserDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<UserDto>>> List([FromQuery] UserListQuery query, CancellationToken cancellationToken) =>
        Ok(await users.ListAsync(query, cancellationToken));

    [HttpGet("summary")]
    [ProducesResponseType<UserSummaryDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<UserSummaryDto>> GetSummary(CancellationToken cancellationToken) =>
        Ok(await users.GetSummaryAsync(cancellationToken));

    [HttpGet("options")]
    [ProducesResponseType<IReadOnlyList<UserOptionDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<UserOptionDto>>> GetOptions(CancellationToken cancellationToken) =>
        Ok(await users.GetOptionsAsync(cancellationToken));

    [HttpGet("{id:int}")]
    [ProducesResponseType<UserDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<UserDto>> Get(int id, CancellationToken cancellationToken) =>
        Ok(await users.GetAsync(id, cancellationToken));

    [HttpPost]
    [ProducesResponseType<UserDto>(StatusCodes.Status201Created)]
    public async Task<ActionResult<UserDto>> Create([FromBody] CreateUserDto dto, CancellationToken cancellationToken)
    {
        var created = await users.CreateAsync(currentUser.Id, dto, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
    }

    [HttpPut("{id:int}")]
    [ProducesResponseType<UserDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<UserDto>> Update(int id, [FromBody] UpdateUserDto dto, CancellationToken cancellationToken) =>
        Ok(await users.UpdateAsync(currentUser.Id, id, dto, cancellationToken));

    [HttpPost("{id:int}/unlock")]
    [ProducesResponseType<UserDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<UserDto>> Unlock(int id, CancellationToken cancellationToken) =>
        Ok(await users.UnlockAsync(currentUser.Id, id, cancellationToken));

    [HttpPost("{id:int}/password")]
    [ProducesResponseType<UserDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<UserDto>> SetPassword(int id, [FromBody] SetPasswordDto dto, CancellationToken cancellationToken) =>
        Ok(await users.SetPasswordAsync(currentUser.Id, id, dto, cancellationToken));

    [HttpGet("{id:int}/audit")]
    [ProducesResponseType<IReadOnlyList<AuditEntryDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AuditEntryDto>>> GetAudit(int id, CancellationToken cancellationToken) =>
        Ok(await users.GetAuditAsync(id, cancellationToken));
}
