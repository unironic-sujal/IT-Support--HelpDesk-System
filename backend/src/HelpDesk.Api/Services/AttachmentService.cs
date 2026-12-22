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

    Task RemoveAsync(int userId, string role, int requestId, int attachmentId, CancellationToken cancellationToken);
}

/// <summary>
/// Attachments (US-12.1 to 12.3). All files of one upload are checked first: if any one is refused, nothing is stored. Access follows
/// the request: whoever can open it can list and download its files (404 otherwise); only the people who can attach may add. A file can be
/// removed by the person who added it (until the request is resolved) and by an Admin: its bytes are deleted and the history keeps one line.
/// </summary>
public sealed class AttachmentService(
    AppDbContext db,
    IAttachmentStorage storage,
    ISettingsService settings,
    TimeProvider clock,
    ILogger<AttachmentService> logger) : IAttachmentService
{
    /// <summary>The width of the history's old and new value columns; a longer file name is cut, keeping its extension.</summary>
    private const int HistoryValueLength = 100;

    public AttachmentRulesDto GetRules() => new(
        settings.GetInt(SettingKeys.UploadMaxFileSizeBytes),
        settings.GetInt(SettingKeys.UploadMaxFilesPerRequest),
        AllowedExtensions());

    public async Task<IReadOnlyList<AttachmentDto>> ListAsync(int userId, string role, int requestId, CancellationToken cancellationToken)
    {
        var request = await LoadAccessAsync(userId, role, requestId, cancellationToken);

        var rows = await db.Attachments
            .AsNoTracking()
            .Where(attachment => attachment.RequestId == requestId)
            .OrderBy(attachment => attachment.CreatedAt)
            .ThenBy(attachment => attachment.Id)
            .Select(attachment => new
            {
                attachment.Id,
                attachment.OriginalFileName,
                attachment.ContentType,
                attachment.SizeBytes,
                UploadedByName = attachment.UploadedBy!.FullName,
                attachment.CreatedAt,
                attachment.UploadedById,
            })
            .ToListAsync(cancellationToken);

        // The server says who may remove each file, so the screen never has to repeat the rule.
        return rows
            .Select(row => new AttachmentDto(
                row.Id,
                row.OriginalFileName,
                row.ContentType,
                row.SizeBytes,
                row.UploadedByName,
                row.CreatedAt,
                RequestPermissions.CanRemoveAttachment(request.Status, row.UploadedById, userId, role)))
            .ToList();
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

                db.RequestHistories.Add(new RequestHistory
                {
                    RequestId = requestId,
                    EventType = Domain.Enums.HistoryEventType.AttachmentAdded,
                    NewValue = FileNameCleaner.Shorten(name, HistoryValueLength),
                    ActorUserId = userId,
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

    public async Task RemoveAsync(int userId, string role, int requestId, int attachmentId, CancellationToken cancellationToken)
    {
        var request = await LoadAccessAsync(userId, role, requestId, cancellationToken);

        var attachment = await db.Attachments
            .Include(item => item.UploadedBy)
            .FirstOrDefaultAsync(item => item.Id == attachmentId && item.RequestId == requestId, cancellationToken)
            ?? throw new NotFoundException("Attachment not found.");

        if (!RequestPermissions.CanRemoveAttachment(request.Status, attachment.UploadedById, userId, role))
        {
            throw attachment.UploadedById == userId
                ? new ConflictException("A resolved request cannot lose files. Reopen it first, or ask an Admin to remove this one.")
                : new ForbiddenException("Only the person who added a file, or an Admin, can remove it.");
        }

        // The bytes go first. If that fails nothing else has changed and the person can try again; the other way round could leave a file
        // nobody can see on the disk, and the reason to remove it is usually that it holds something private.
        storage.Delete(attachment.StoredFileName);

        db.Attachments.Remove(attachment);
        db.RequestHistories.Add(new RequestHistory
        {
            RequestId = requestId,
            EventType = Domain.Enums.HistoryEventType.AttachmentRemoved,
            OldValue = FileNameCleaner.Shorten(attachment.OriginalFileName, HistoryValueLength),
            Reason = attachment.UploadedById == userId ? null : $"Added by {attachment.UploadedBy!.FullName}",
            ActorUserId = userId,
            CreatedAt = clock.GetUtcNow(),
        });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Someone else removed the same file a moment ago, so it is gone either way.
            throw new NotFoundException("Attachment not found.");
        }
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
