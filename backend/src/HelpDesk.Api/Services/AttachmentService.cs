using FluentValidation;
using FluentValidation.Results;
using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Services.Attachments;
using HelpDesk.Api.Services.Workflow;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

/// <summary>A file that arrived with an upload: the name the browser sent and a way to read its bytes.</summary>
public sealed record IncomingFile(string FileName, Stream Content);

public sealed record AttachmentDownload(Stream Content, string FileName, string ContentType) : IAsyncDisposable
{
    public ValueTask DisposeAsync() => Content.DisposeAsync();
}

public interface IAttachmentService
{
    AttachmentRulesDto GetRules();

    Task<IReadOnlyList<AttachmentDto>> ListAsync(int userId, string role, int requestId, CancellationToken cancellationToken);

    Task<IReadOnlyList<AttachmentDto>> AddAsync(int userId, string role, int requestId, IReadOnlyList<IncomingFile> files, CancellationToken cancellationToken);

    Task<AttachmentDownload> DownloadAsync(int userId, string role, int requestId, int attachmentId, CancellationToken cancellationToken);
}

/// <summary>
/// Attachments (US-12.1 to 12.3). All files of one upload are checked first: if any one is refused, nothing is stored. Access follows
/// the request: whoever can open it can list and download its files (404 otherwise); only the people who can attach may add.
/// </summary>
public sealed class AttachmentService(
    AppDbContext db,
    IAttachmentStorage storage,
    ISettingsService settings,
    TimeProvider clock,
    ILogger<AttachmentService> logger) : IAttachmentService
{
    public AttachmentRulesDto GetRules() => new(
        settings.GetInt(SettingKeys.UploadMaxFileSizeBytes),
        settings.GetInt(SettingKeys.UploadMaxFilesPerRequest),
        AllowedExtensions());

    public async Task<IReadOnlyList<AttachmentDto>> ListAsync(int userId, string role, int requestId, CancellationToken cancellationToken)
    {
        _ = await LoadAccessAsync(userId, role, requestId, cancellationToken);

        return await db.Attachments
            .AsNoTracking()
            .Where(attachment => attachment.RequestId == requestId)
            .OrderBy(attachment => attachment.CreatedAt)
            .ThenBy(attachment => attachment.Id)
            .Select(attachment => new AttachmentDto(
                attachment.Id,
                attachment.OriginalFileName,
                attachment.ContentType,
                attachment.SizeBytes,
                attachment.UploadedBy!.FullName,
                attachment.CreatedAt))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AttachmentDto>> AddAsync(int userId, string role, int requestId, IReadOnlyList<IncomingFile> files, CancellationToken cancellationToken)
    {
        var request = await LoadAccessAsync(userId, role, requestId, cancellationToken);

        if (!RequestPermissions.CanAttach(request.Status, request.RequesterId, request.AssigneeId, userId, role))
        {
            throw request.Status == Domain.Enums.RequestStatus.Resolved
                ? new ConflictException("A resolved request cannot get new files. Reopen it first.")
                : new ForbiddenException("You cannot add files to this request.");
        }

        var max = settings.GetInt(SettingKeys.UploadMaxFilesPerRequest);
        if (files.Count == 0)
        {
            throw Refuse("Choose at least one file.");
        }

        var existing = await db.Attachments.CountAsync(attachment => attachment.RequestId == requestId, cancellationToken);
        if (existing + files.Count > max)
        {
            throw Refuse($"A request can have at most {max} files. This one has {existing} already.");
        }

        var prepared = new List<(string Name, string Extension, string ContentType, byte[] Bytes)>();
        var problems = new List<string>();
        foreach (var file in files)
        {
            var name = FileNameCleaner.Clean(file.FileName);
            var problem = await CheckAsync(name, file.Content, cancellationToken);
            if (problem.Error is not null)
            {
                problems.Add($"{name}: {problem.Error}");
            }
            else
            {
                prepared.Add((name, problem.Extension, problem.ContentType!, problem.Bytes!));
            }
        }

        if (problems.Count > 0)
        {
            throw Refuse([.. problems]);
        }

        var now = clock.GetUtcNow();
        var saved = new List<string>();
        try
        {
            foreach (var (name, extension, contentType, bytes) in prepared)
            {
                var storedName = FileAttachmentStorage.NewStoredName(extension);
                await storage.SaveAsync(storedName, bytes, cancellationToken);
                saved.Add(storedName);

                db.Attachments.Add(new Attachment
                {
                    RequestId = requestId,
                    UploadedById = userId,
                    OriginalFileName = name,
                    StoredFileName = storedName,
                    ContentType = contentType,
                    SizeBytes = bytes.Length,
                    CreatedAt = now,
                });
            }

            await db.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            // Nothing is kept when any part fails: take back the files already written.
            foreach (var storedName in saved)
            {
                TryDelete(storedName);
            }

            throw;
        }

        return await ListAsync(userId, role, requestId, cancellationToken);
    }

    public async Task<AttachmentDownload> DownloadAsync(int userId, string role, int requestId, int attachmentId, CancellationToken cancellationToken)
    {
        _ = await LoadAccessAsync(userId, role, requestId, cancellationToken);

        var attachment = await db.Attachments
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == attachmentId && item.RequestId == requestId, cancellationToken)
            ?? throw new NotFoundException("Attachment not found.");

        var content = storage.Open(attachment.StoredFileName);
        if (content is null)
        {
            logger.LogError("Attachment {AttachmentId} of request {RequestId} is in the database but its file is missing", attachment.Id, requestId);
            throw new NotFoundException("The file is no longer available.");
        }

        return new AttachmentDownload(content, attachment.OriginalFileName, attachment.ContentType);
    }

    private async Task<(string? Error, string Extension, string? ContentType, byte[]? Bytes)> CheckAsync(string name, Stream content, CancellationToken cancellationToken)
    {
        var extension = Path.GetExtension(name).TrimStart('.').ToLowerInvariant();
        var allowed = AllowedExtensions();
        if (extension.Length == 0 || !allowed.Contains(extension))
        {
            return ($"Only {string.Join(", ", allowed.Select(item => item.ToUpperInvariant()))} files can be attached.", extension, null, null);
        }

        var limit = settings.GetInt(SettingKeys.UploadMaxFileSizeBytes);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await content.ReadAsync(chunk, cancellationToken)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > limit)
            {
                return ($"The file is larger than {FormatSize(limit)}.", extension, null, null);
            }
        }

        if (buffer.Length == 0)
        {
            return ("The file is empty.", extension, null, null);
        }

        var bytes = buffer.ToArray();
        var contentType = FileSignatures.Detect(bytes, extension);
        return contentType is null
            ? ("The contents do not match a ." + extension + " file.", extension, null, null)
            : (null, extension, contentType, bytes);
    }

    /// <summary>The request's owners and status, or 404 when the user may not open it. The approver of a request can read its files.</summary>
    private async Task<(int RequesterId, int? AssigneeId, Domain.Enums.RequestStatus Status)> LoadAccessAsync(int userId, string role, int requestId, CancellationToken cancellationToken)
    {
        var request = await db.Requests
            .AsNoTracking()
            .Where(item => item.Id == requestId)
            .Select(item => new { item.RequesterId, item.AssigneeId, item.Status })
            .FirstOrDefaultAsync(cancellationToken);

        if (request is null
            || !RequestPermissions.CanView(request.RequesterId, request.AssigneeId, userId, role, await db.IsApproverAsync(requestId, userId, cancellationToken)))
        {
            throw new NotFoundException("Request not found.");
        }

        return (request.RequesterId, request.AssigneeId, request.Status);
    }

    private IReadOnlyList<string> AllowedExtensions() =>
        settings.GetString(SettingKeys.UploadAllowedExtensions)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(item => item.TrimStart('.').ToLowerInvariant())
            .Distinct()
            .ToList();

    private void TryDelete(string storedName)
    {
        try
        {
            storage.Delete(storedName);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "A stored file could not be removed after a failed upload");
        }
    }

    private static ValidationException Refuse(params string[] messages) =>
        new(messages.Select(message => new ValidationFailure("files", message)));

    private static string FormatSize(long bytes) => bytes >= 1024 * 1024 ? $"{bytes / (1024d * 1024d):0.#} MB" : $"{bytes / 1024d:0.#} KB";
}
