using System.Text.RegularExpressions;

namespace HelpDesk.Api.Services.Attachments;

/// <summary>Where the bytes of attachments live. The name on disk is always one we made up, never anything the user typed (US-12.2).</summary>
public interface IAttachmentStorage
{
    Task SaveAsync(string storedName, byte[] content, CancellationToken cancellationToken);

    /// <summary>The file, or null when it is no longer there.</summary>
    Stream? Open(string storedName);

    void Delete(string storedName);

    /// <summary>Removes every stored file. Used by the test reset only.</summary>
    void Clear();
}

public sealed partial class FileAttachmentStorage : IAttachmentStorage
{
    private readonly string root;

    public FileAttachmentStorage(IConfiguration configuration, IHostEnvironment environment)
    {
        var configured = configuration["Storage:UploadPath"];
        root = Path.GetFullPath(string.IsNullOrWhiteSpace(configured) ? "uploads" : configured, environment.ContentRootPath);
        Directory.CreateDirectory(root);
    }

    [GeneratedRegex(@"^[0-9a-f]{32}\.[a-z0-9]{1,8}$")]
    private static partial Regex StoredNamePattern();

    /// <summary>A new random name that keeps the (already checked) extension.</summary>
    public static string NewStoredName(string extension) => $"{Guid.NewGuid():N}.{extension.ToLowerInvariant()}";

    public async Task SaveAsync(string storedName, byte[] content, CancellationToken cancellationToken)
    {
        var path = PathFor(storedName);
        await File.WriteAllBytesAsync(path, content, cancellationToken);
    }

    public Stream? Open(string storedName)
    {
        var path = PathFor(storedName);
        return File.Exists(path) ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous | FileOptions.SequentialScan) : null;
    }

    public void Delete(string storedName)
    {
        var path = PathFor(storedName);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    public void Clear()
    {
        foreach (var file in Directory.EnumerateFiles(root))
        {
            File.Delete(file);
        }
    }

    private string PathFor(string storedName)
    {
        if (!StoredNamePattern().IsMatch(storedName))
        {
            throw new ArgumentException("That is not a stored file name.", nameof(storedName));
        }

        var path = Path.GetFullPath(Path.Combine(root, storedName));
        if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new ArgumentException("That is not a stored file name.", nameof(storedName));
        }

        return path;
    }
}
