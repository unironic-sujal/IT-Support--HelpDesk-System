using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Auth;
using HelpDesk.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HelpDesk.Api.Controllers;

/// <summary>Files on a request. Access follows the request: no access means 404, and there is no public URL for any file (US-12.2, US-12.3).</summary>
[ApiController]
[Authorize]
public sealed class AttachmentsController(IAttachmentService attachments, ICurrentUser currentUser) : ControllerBase
{
    private const long MaxUploadBytes = 30 * 1024 * 1024;

    [HttpGet("api/attachments/rules")]
    [ProducesResponseType<AttachmentRulesDto>(StatusCodes.Status200OK)]
    public ActionResult<AttachmentRulesDto> GetRules() => Ok(attachments.GetRules());

    [HttpGet("api/requests/{requestId:int}/attachments")]
    [ProducesResponseType<IReadOnlyList<AttachmentDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AttachmentDto>>> List(int requestId, CancellationToken cancellationToken) =>
        Ok(await attachments.ListAsync(currentUser.Id, currentUser.Role, requestId, cancellationToken));

    [HttpPost("api/requests/{requestId:int}/attachments")]
    [RequestSizeLimit(MaxUploadBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxUploadBytes)]
    [Consumes("multipart/form-data")]
    [ProducesResponseType<IReadOnlyList<AttachmentDto>>(StatusCodes.Status201Created)]
    public async Task<ActionResult<IReadOnlyList<AttachmentDto>>> Add(int requestId, [FromForm] IFormFileCollection files, CancellationToken cancellationToken)
    {
        var incoming = new List<IncomingFile>();
        try
        {
            foreach (var file in files)
            {
                incoming.Add(new IncomingFile(file.FileName, file.OpenReadStream()));
            }

            var saved = await attachments.AddAsync(currentUser.Id, currentUser.Role, requestId, incoming, cancellationToken);
            return StatusCode(StatusCodes.Status201Created, saved);
        }
        finally
        {
            foreach (var file in incoming)
            {
                await file.Content.DisposeAsync();
            }
        }
    }

    [HttpGet("api/requests/{requestId:int}/attachments/{attachmentId:int}")]
    public async Task<IActionResult> Download(int requestId, int attachmentId, CancellationToken cancellationToken)
    {
        var file = await attachments.DownloadAsync(currentUser.Id, currentUser.Role, requestId, attachmentId, cancellationToken);

        // Always a download, never shown in the page, and the browser must not guess another type.
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "private, no-store";
        return File(file.Content, file.ContentType, file.FileName);
    }

    /// <summary>Deletes the file's bytes and its row. Whoever added it may (until the request is resolved), and an Admin always may.</summary>
    [HttpDelete("api/requests/{requestId:int}/attachments/{attachmentId:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Remove(int requestId, int attachmentId, CancellationToken cancellationToken)
    {
        await attachments.RemoveAsync(currentUser.Id, currentUser.Role, requestId, attachmentId, cancellationToken);
        return NoContent();
    }
}
