using HelpDesk.Api.Services.Attachments;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Moq;
using Xunit;

namespace HelpDesk.UnitTests.Services.Attachments;

public sealed class FileAttachmentStorageTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "helpdesk-tests-" + Guid.NewGuid().ToString("N"));

    private FileAttachmentStorage Create()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Storage:UploadPath"] = root }).Build();
        var environment = new Mock<IHostEnvironment>();
        environment.Setup(item => item.ContentRootPath).Returns(Path.GetTempPath());
        return new FileAttachmentStorage(configuration, environment.Object);
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task A_file_is_saved_under_its_stored_name_and_read_back()
    {
        var storage = Create();
        var name = FileAttachmentStorage.NewStoredName("PNG");

        await storage.SaveAsync(name, [1, 2, 3], default);

        using var stream = storage.Open(name)!;
        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy);
        Assert.Equal([1, 2, 3], copy.ToArray());
        Assert.Matches(@"^[0-9a-f]{32}\.png$", name);
        Assert.True(File.Exists(Path.Combine(root, name)));
    }

    [Fact]
    public void A_missing_file_opens_as_null() => Assert.Null(Create().Open("0123456789abcdef0123456789abcdef.png"));

    [Theory]
    [InlineData("../../x.txt")]
    [InlineData("..\\x.txt")]
    [InlineData("x.txt")]
    [InlineData("0123456789abcdef0123456789abcdef.png/../../x")]
    [InlineData("/etc/passwd")]
    [InlineData("")]
    public async Task A_crafted_name_cannot_reach_outside_the_folder(string name)
    {
        var storage = Create();

        await Assert.ThrowsAsync<ArgumentException>(() => storage.SaveAsync(name, [1], default));
        Assert.Throws<ArgumentException>(() => storage.Open(name));
        Assert.Throws<ArgumentException>(() => storage.Delete(name));
    }

    [Fact]
    public async Task Delete_and_clear_remove_files()
    {
        var storage = Create();
        var first = FileAttachmentStorage.NewStoredName("txt");
        var second = FileAttachmentStorage.NewStoredName("txt");
        await storage.SaveAsync(first, [1], default);
        await storage.SaveAsync(second, [2], default);

        storage.Delete(first);
        Assert.Null(storage.Open(first));
        using (var stream = storage.Open(second))
        {
            Assert.NotNull(stream);
        }

        storage.Clear();
        Assert.Null(storage.Open(second));
    }
}
