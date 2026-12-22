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
    public async Task Adding_files_leaves_one_history_line_each_with_the_name_and_who_added_it()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();

        await AddAsync(host, id, Ravi, Roles.Requester, File("screen.png"), File("notes.txt", "hello"u8.ToArray()));

        var lines = await host.Db.RequestHistories.Where(item => item.EventType == HistoryEventType.AttachmentAdded).OrderBy(item => item.Id).ToListAsync();
        Assert.Equal(["screen.png", "notes.txt"], lines.Select(item => item.NewValue));
        Assert.All(lines, item => Assert.Equal(Ravi, item.ActorUserId));
        Assert.All(lines, item => Assert.Equal(host.Clock.GetUtcNow(), item.CreatedAt));
    }

    [Fact]
    public async Task A_file_name_too_long_for_the_history_is_cut_but_keeps_its_extension()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();

        var list = await AddAsync(host, id, Ravi, Roles.Requester, File(new string('a', 150) + ".png"));
        await host.Attachments.RemoveAsync(Ravi, Roles.Requester, id, list[0].Id, default);

        var added = await host.Db.RequestHistories.SingleAsync(item => item.EventType == HistoryEventType.AttachmentAdded);
        var removed = await host.Db.RequestHistories.SingleAsync(item => item.EventType == HistoryEventType.AttachmentRemoved);
        Assert.Equal(100, added.NewValue!.Length);
        Assert.EndsWith(".png", added.NewValue);
        Assert.Equal(added.NewValue, removed.OldValue);
    }

    [Fact]
    public async Task The_person_who_added_a_file_can_remove_it_and_its_bytes_are_deleted_with_one_history_line()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        var list = await AddAsync(host, id, Ravi, Roles.Requester, File("screen.png"), File("keep.png"));
        var storedName = (await host.Db.Attachments.SingleAsync(item => item.OriginalFileName == "screen.png")).StoredFileName;

        await host.Attachments.RemoveAsync(Ravi, Roles.Requester, id, list[0].Id, default);

        Assert.False(host.Storage.Files.ContainsKey(storedName));
        Assert.Equal(["keep.png"], (await host.Db.Attachments.ToListAsync()).Select(item => item.OriginalFileName));
        Assert.Single(host.Storage.Files);
        var line = await host.Db.RequestHistories.SingleAsync(item => item.EventType == HistoryEventType.AttachmentRemoved);
        Assert.Equal("screen.png", line.OldValue);
        Assert.Null(line.NewValue);
        Assert.Null(line.Reason);
        Assert.Equal(Ravi, line.ActorUserId);
    }

    [Fact]
    public async Task Removing_a_file_frees_its_place_in_the_five_file_limit()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        var list = await AddAsync(host, id, Ravi, Roles.Requester, File("1.png"), File("2.png"), File("3.png"), File("4.png"), File("5.png"));
        await ErrorsAsync(() => AddAsync(host, id, Ravi, Roles.Requester, File("6.png")));

        await host.Attachments.RemoveAsync(Ravi, Roles.Requester, id, list[2].Id, default);

        Assert.Equal(5, (await AddAsync(host, id, Ravi, Roles.Requester, File("6.png"))).Count);
    }

    [Fact]
    public async Task An_admin_can_remove_a_file_somebody_else_added_and_the_history_names_who_added_it()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        var list = await AddAsync(host, id, Ravi, Roles.Requester, File("password-on-screen.png"));

        await host.Attachments.RemoveAsync(Asha, Roles.Admin, id, list[0].Id, default);

        Assert.Empty(host.Db.Attachments);
        Assert.Empty(host.Storage.Files);
        var line = await host.Db.RequestHistories.SingleAsync(item => item.EventType == HistoryEventType.AttachmentRemoved);
        Assert.Equal("password-on-screen.png", line.OldValue);
        Assert.Equal("Added by Ravi Requester", line.Reason);
        Assert.Equal(Asha, line.ActorUserId);
    }

    [Fact]
    public async Task The_assignee_can_remove_their_own_file_but_not_the_requesters_and_the_requester_cannot_remove_the_assignees()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await AddAsync(host, id, Ravi, Roles.Requester, File("from-ravi.png"));
        await AddAsync(host, id, Sam, Roles.Assignee, File("from-sam.png"));
        var all = await host.Attachments.ListAsync(Sam, Roles.Assignee, id, default);
        var fromRavi = all.Single(item => item.FileName == "from-ravi.png").Id;
        var fromSam = all.Single(item => item.FileName == "from-sam.png").Id;

        await Assert.ThrowsAsync<ForbiddenException>(() => host.Attachments.RemoveAsync(Sam, Roles.Assignee, id, fromRavi, default));
        await Assert.ThrowsAsync<ForbiddenException>(() => host.Attachments.RemoveAsync(Ravi, Roles.Requester, id, fromSam, default));
        Assert.Equal(2, await host.Db.Attachments.CountAsync());

        await host.Attachments.RemoveAsync(Sam, Roles.Assignee, id, fromSam, default);

        Assert.Equal(["from-ravi.png"], (await host.Db.Attachments.ToListAsync()).Select(item => item.OriginalFileName));
    }

    [Fact]
    public async Task An_approver_who_can_read_the_files_cannot_remove_any()
    {
        var host = await CreateAsync();
        var created = await host.RaiseVpnAsync();
        var list = await AddAsync(host, created.Id, Ravi, Roles.Requester, File("evidence.png"));

        await Assert.ThrowsAsync<ForbiddenException>(() => host.Attachments.RemoveAsync(Meera, Roles.Requester, created.Id, list[0].Id, default));
        Assert.Single(host.Db.Attachments);
    }

    [Fact]
    public async Task On_a_resolved_request_the_uploader_is_told_to_reopen_or_ask_an_admin_and_an_admin_can_still_remove_it()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        var list = await AddAsync(host, id, Ravi, Roles.Requester, File("screen.png"), File("leaked.png"));
        await host.StartAsync(id);
        await host.ResolveAsync(id);

        var refused = await Assert.ThrowsAsync<ConflictException>(() => host.Attachments.RemoveAsync(Ravi, Roles.Requester, id, list[0].Id, default));
        Assert.Contains("Reopen it first, or ask an Admin", refused.Message);
        Assert.Equal(2, await host.Db.Attachments.CountAsync());

        await host.Attachments.RemoveAsync(Asha, Roles.Admin, id, list[1].Id, default);

        Assert.Equal(["screen.png"], (await host.Db.Attachments.ToListAsync()).Select(item => item.OriginalFileName));
    }

    [Fact]
    public async Task The_list_tells_each_viewer_which_files_they_may_remove()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await AddAsync(host, id, Ravi, Roles.Requester, File("from-ravi.png"));
        await AddAsync(host, id, Sam, Roles.Assignee, File("from-sam.png"));

        string Removable(IReadOnlyList<AttachmentDto> list) => string.Join(",", list.Where(item => item.CanRemove).Select(item => item.FileName));

        Assert.Equal("from-ravi.png", Removable(await host.Attachments.ListAsync(Ravi, Roles.Requester, id, default)));
        Assert.Equal("from-sam.png", Removable(await host.Attachments.ListAsync(Sam, Roles.Assignee, id, default)));
        Assert.Equal("from-ravi.png,from-sam.png", Removable(await host.Attachments.ListAsync(Asha, Roles.Admin, id, default)));

        await host.StartAsync(id);
        await host.ResolveAsync(id);
        Assert.Equal("", Removable(await host.Attachments.ListAsync(Ravi, Roles.Requester, id, default)));
        Assert.Equal("from-ravi.png,from-sam.png", Removable(await host.Attachments.ListAsync(Asha, Roles.Admin, id, default)));
    }

    [Fact]
    public async Task Someone_who_cannot_open_the_request_gets_404_when_removing_and_nothing_is_deleted()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        var list = await AddAsync(host, id, Ravi, Roles.Requester, File("screen.png"));

        await Assert.ThrowsAsync<NotFoundException>(() => host.Attachments.RemoveAsync(Priya, Roles.Requester, id, list[0].Id, default));
        await Assert.ThrowsAsync<NotFoundException>(() => host.Attachments.RemoveAsync(Neha, Roles.Assignee, id, list[0].Id, default));
        await Assert.ThrowsAsync<NotFoundException>(() => host.Attachments.RemoveAsync(Ravi, Roles.Requester, 9999, list[0].Id, default));
        Assert.Single(host.Db.Attachments);
        Assert.Single(host.Storage.Files);
    }

    [Fact]
    public async Task A_file_cannot_be_removed_through_another_request_and_a_removed_file_is_gone_for_a_second_try()
    {
        var host = await CreateAsync();
        var first = await host.RaiseHardwareAsync();
        var second = await host.RaiseHardwareAsync();
        var list = await AddAsync(host, first, Ravi, Roles.Requester, File("screen.png"));

        await Assert.ThrowsAsync<NotFoundException>(() => host.Attachments.RemoveAsync(Ravi, Roles.Requester, second, list[0].Id, default));
        Assert.Single(host.Db.Attachments);

        await host.Attachments.RemoveAsync(Ravi, Roles.Requester, first, list[0].Id, default);
        await Assert.ThrowsAsync<NotFoundException>(() => host.Attachments.RemoveAsync(Ravi, Roles.Requester, first, list[0].Id, default));
        Assert.Single(host.Db.RequestHistories.Where(item => item.EventType == HistoryEventType.AttachmentRemoved));
    }

    [Fact]
    public async Task A_file_already_missing_from_disk_can_still_be_removed_so_the_broken_entry_goes_away()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        var list = await AddAsync(host, id, Ravi, Roles.Requester, File("screen.png"));
        host.Storage.Files.Clear();

        await host.Attachments.RemoveAsync(Ravi, Roles.Requester, id, list[0].Id, default);

        Assert.Empty(host.Db.Attachments);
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
