using FluentValidation;
using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static HelpDesk.UnitTests.Services.WorkflowTestHost;

namespace HelpDesk.UnitTests.Services;

public class AttachmentServiceTests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];

    private static IncomingFile File(string name, byte[]? bytes = null) => new(name, new MemoryStream(bytes ?? Png));

    private static Task<IReadOnlyList<AttachmentDto>> AddAsync(WorkflowTestHost host, int id, int actor, string role, params IncomingFile[] files) =>
        host.Attachments.AddAsync(actor, role, id, files, default);

    private static async Task<string[]> ErrorsAsync(Func<Task> action) =>
        (await Assert.ThrowsAsync<ValidationException>(action)).Errors.Select(error => error.ErrorMessage).ToArray();

    [Fact]
    public async Task The_requester_attaches_a_file_and_the_list_shows_who_added_it()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();

        var list = await AddAsync(host, id, Ravi, Roles.Requester, File("screen.png"));

        var item = Assert.Single(list);
        Assert.Equal("screen.png", item.FileName);
        Assert.Equal("image/png", item.ContentType);
        Assert.Equal(Png.Length, item.SizeBytes);
        Assert.Equal("Ravi Requester", item.UploadedByName);
        Assert.Equal(host.Clock.GetUtcNow(), item.CreatedAt);
    }

    [Fact]
    public async Task The_file_is_stored_under_a_random_name_and_the_original_name_is_only_data()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();

        await AddAsync(host, id, Ravi, Roles.Requester, File("../../screen.png"));

        var row = await host.Db.Attachments.SingleAsync();
        Assert.Equal("screen.png", row.OriginalFileName);
        Assert.Matches(@"^[0-9a-f]{32}\.png$", row.StoredFileName);
        Assert.Equal(Png, host.Storage.Files[row.StoredFileName]);
    }

    [Fact]
    public async Task A_program_renamed_to_png_is_refused_and_nothing_is_stored()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();

        var errors = await ErrorsAsync(() => AddAsync(host, id, Ravi, Roles.Requester, File("virus.png", [0x4D, 0x5A, 0x90, 0x00])));

        Assert.Equal(["virus.png: The contents do not match a .png file."], errors);
        Assert.Empty(host.Storage.Files);
        Assert.Empty(host.Db.Attachments);
    }

    [Theory]
    [InlineData("tool.exe")]
    [InlineData("page.html")]
    [InlineData("noextension")]
    public async Task A_type_that_is_not_allowed_is_refused_with_the_list_of_allowed_types(string name)
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();

        var errors = await ErrorsAsync(() => AddAsync(host, id, Ravi, Roles.Requester, File(name)));

        Assert.Contains("Only PNG, JPG, JPEG, PDF, TXT, LOG files can be attached.", Assert.Single(errors));
        Assert.Empty(host.Storage.Files);
    }

    [Fact]
    public async Task An_empty_file_is_refused()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();

        var errors = await ErrorsAsync(() => AddAsync(host, id, Ravi, Roles.Requester, File("empty.txt", [])));

        Assert.Equal(["empty.txt: The file is empty."], errors);
    }

    [Fact]
    public async Task A_file_over_the_size_limit_is_refused_but_exactly_the_limit_is_fine()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        var limit = 5 * 1024 * 1024;

        var errors = await ErrorsAsync(() => AddAsync(host, id, Ravi, Roles.Requester, File("big.txt", new byte[limit + 1].Select(_ => (byte)'a').ToArray())));
        Assert.Equal(["big.txt: The file is larger than 5 MB."], errors);
        Assert.Empty(host.Storage.Files);

        var list = await AddAsync(host, id, Ravi, Roles.Requester, File("max.txt", new byte[limit].Select(_ => (byte)'a').ToArray()));
        Assert.Single(list);
    }

    [Fact]
    public async Task One_bad_file_among_good_ones_stores_none_of_them()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();

        var errors = await ErrorsAsync(() => AddAsync(host, id, Ravi, Roles.Requester, File("good.png"), File("bad.png", [1, 2, 3]), File("also-good.txt", "hello"u8.ToArray())));

        Assert.Single(errors);
        Assert.Empty(host.Storage.Files);
        Assert.Empty(host.Db.Attachments);
    }

    [Fact]
    public async Task At_most_five_files_can_be_on_a_request_counting_the_ones_already_there()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await AddAsync(host, id, Ravi, Roles.Requester, File("1.png"), File("2.png"), File("3.png"), File("4.png"));

        var errors = await ErrorsAsync(() => AddAsync(host, id, Ravi, Roles.Requester, File("5.png"), File("6.png")));
        Assert.Equal(["A request can have at most 5 files. This one has 4 already."], errors);
        Assert.Equal(4, host.Storage.Files.Count);

        var list = await AddAsync(host, id, Ravi, Roles.Requester, File("5.png"));
        Assert.Equal(5, list.Count);
    }

    [Fact]
    public async Task An_upload_with_no_files_is_refused()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();

        Assert.Equal(["Choose at least one file."], await ErrorsAsync(() => AddAsync(host, id, Ravi, Roles.Requester)));
    }

    [Fact]
    public async Task The_assignee_and_an_admin_can_add_files_and_each_is_named_as_the_uploader()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();

        await AddAsync(host, id, Sam, Roles.Assignee, File("from-sam.png"));
        var list = await AddAsync(host, id, Asha, Roles.Admin, File("from-asha.png"));

        Assert.Equal(["Sam Assignee", "Asha Admin"], list.Select(item => item.UploadedByName));
    }

    [Fact]
    public async Task Someone_who_cannot_open_the_request_gets_404_for_every_operation()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        var list = await AddAsync(host, id, Ravi, Roles.Requester, File("screen.png"));

        await Assert.ThrowsAsync<NotFoundException>(() => host.Attachments.ListAsync(Priya, Roles.Requester, id, default));
        await Assert.ThrowsAsync<NotFoundException>(() => AddAsync(host, id, Priya, Roles.Requester, File("x.png")));
        await Assert.ThrowsAsync<NotFoundException>(() => host.Attachments.DownloadAsync(Priya, Roles.Requester, id, list[0].Id, default));
        await Assert.ThrowsAsync<NotFoundException>(() => host.Attachments.DownloadAsync(Neha, Roles.Assignee, id, list[0].Id, default));
        await Assert.ThrowsAsync<NotFoundException>(() => host.Attachments.ListAsync(Ravi, Roles.Requester, 9999, default));
    }

    [Fact]
    public async Task An_approver_can_read_and_download_the_files_but_not_add_any()
    {
        var host = await CreateAsync();
        var created = await host.RaiseVpnAsync();
        var list = await AddAsync(host, created.Id, Ravi, Roles.Requester, File("evidence.png"));

        Assert.Single(await host.Attachments.ListAsync(Meera, Roles.Requester, created.Id, default));
        await using var download = await host.Attachments.DownloadAsync(Meera, Roles.Requester, created.Id, list[0].Id, default);
        Assert.Equal("evidence.png", download.FileName);
        await Assert.ThrowsAsync<ForbiddenException>(() => AddAsync(host, created.Id, Meera, Roles.Requester, File("more.png")));
    }

    [Fact]
    public async Task A_resolved_request_takes_no_new_files_from_anyone()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await host.StartAsync(id);
        await host.ResolveAsync(id);

        await Assert.ThrowsAsync<ConflictException>(() => AddAsync(host, id, Ravi, Roles.Requester, File("late.png")));
        await Assert.ThrowsAsync<ConflictException>(() => AddAsync(host, id, Asha, Roles.Admin, File("late.png")));
    }

    [Fact]
    public async Task A_download_returns_the_stored_bytes_with_the_type_found_in_the_file()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        var list = await AddAsync(host, id, Ravi, Roles.Requester, File("screen.png"));

        await using var download = await host.Attachments.DownloadAsync(Sam, Roles.Assignee, id, list[0].Id, default);
        using var copy = new MemoryStream();
        await download.Content.CopyToAsync(copy);

        Assert.Equal(Png, copy.ToArray());
        Assert.Equal("image/png", download.ContentType);
    }

    [Fact]
    public async Task A_file_cannot_be_downloaded_through_another_request()
    {
        var host = await CreateAsync();
        var first = await host.RaiseHardwareAsync();
        var second = await host.RaiseHardwareAsync();
        var list = await AddAsync(host, first, Ravi, Roles.Requester, File("screen.png"));

        await Assert.ThrowsAsync<NotFoundException>(() => host.Attachments.DownloadAsync(Ravi, Roles.Requester, second, list[0].Id, default));
    }

    [Fact]
    public async Task A_file_that_is_gone_from_disk_is_a_404_not_a_crash()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        var list = await AddAsync(host, id, Ravi, Roles.Requester, File("screen.png"));
        host.Storage.Files.Clear();

        await Assert.ThrowsAsync<NotFoundException>(() => host.Attachments.DownloadAsync(Ravi, Roles.Requester, id, list[0].Id, default));
    }

    [Fact]
    public async Task The_rules_come_from_the_settings()
    {
        var host = await CreateAsync();

        var rules = host.Attachments.GetRules();

        Assert.Equal(5 * 1024 * 1024, rules.MaxFileSizeBytes);
        Assert.Equal(5, rules.MaxFilesPerRequest);
        Assert.Equal(["png", "jpg", "jpeg", "pdf", "txt", "log"], rules.AllowedExtensions);
    }
}
