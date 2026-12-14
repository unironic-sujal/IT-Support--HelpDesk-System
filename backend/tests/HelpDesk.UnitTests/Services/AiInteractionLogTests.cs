using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Services;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;
using static HelpDesk.UnitTests.Services.WorkflowTestHost;

namespace HelpDesk.UnitTests.Services;

public class AiInteractionLogTests
{
    private static async Task<(WorkflowTestHost Host, AiInteractionLog Sut)> CreateAsync()
    {
        var host = await WorkflowTestHost.CreateAsync();
        return (host, new AiInteractionLog(host.Db, host.Clock));
    }

    [Fact]
    public async Task Showing_help_is_recorded_without_any_text()
    {
        var (host, sut) = await CreateAsync();

        var id = await sut.ShownAsync(AiInteractionKind.Intake, Ravi, "Gemini", false, null, CancellationToken.None);

        var row = await host.Db.AiInteractions.SingleAsync(item => item.Id == id);
        Assert.Equal(AiInteractionKind.Intake, row.Kind);
        Assert.Equal(Ravi, row.UserId);
        Assert.Equal("Gemini", row.Provider);
        Assert.False(row.IsFallback);
        Assert.Equal(AiInteractionOutcome.Shown, row.Outcome);
        Assert.Equal(host.Clock.GetUtcNow(), row.CreatedAt);
        Assert.Null(row.UpdatedAt);
        Assert.Null(row.RequestId);
    }

    [Fact]
    public async Task A_long_provider_name_is_cut_to_fit_the_column()
    {
        var (host, sut) = await CreateAsync();

        var id = await sut.ShownAsync(AiInteractionKind.AssigneeSuggestion, Asha, new string('p', 80), true, null, CancellationToken.None);

        Assert.Equal(30, (await host.Db.AiInteractions.SingleAsync(item => item.Id == id)).Provider.Length);
    }

    [Fact]
    public async Task The_person_who_was_shown_the_help_can_mark_it_used_once_and_it_is_linked_to_the_request()
    {
        var (host, sut) = await CreateAsync();
        var requestId = await host.RaiseHardwareAsync();
        var id = await sut.ShownAsync(AiInteractionKind.Intake, Ravi, "RuleBased", true, null, CancellationToken.None);
        host.Clock.Advance(TimeSpan.FromMinutes(3));

        Assert.True(await sut.MarkUsedAsync(id, Ravi, AiInteractionKind.Intake, requestId, CancellationToken.None));
        Assert.False(await sut.MarkUsedAsync(id, Ravi, AiInteractionKind.Intake, requestId, CancellationToken.None));

        var row = await host.Db.AiInteractions.SingleAsync(item => item.Id == id);
        Assert.Equal(AiInteractionOutcome.Used, row.Outcome);
        Assert.Equal(requestId, row.RequestId);
        Assert.Equal(host.Clock.GetUtcNow(), row.UpdatedAt);
    }

    [Fact]
    public async Task Nobody_else_and_no_other_kind_can_mark_it_used()
    {
        var (host, sut) = await CreateAsync();
        var requestId = await host.RaiseHardwareAsync();
        var id = await sut.ShownAsync(AiInteractionKind.Intake, Ravi, "RuleBased", false, null, CancellationToken.None);

        Assert.False(await sut.MarkUsedAsync(id, Priya, AiInteractionKind.Intake, requestId, CancellationToken.None));
        Assert.False(await sut.MarkUsedAsync(id, Ravi, AiInteractionKind.AssigneeSuggestion, requestId, CancellationToken.None));
        Assert.False(await sut.MarkUsedAsync(id + 99, Ravi, AiInteractionKind.Intake, requestId, CancellationToken.None));

        Assert.Equal(AiInteractionOutcome.Shown, (await host.Db.AiInteractions.SingleAsync(item => item.Id == id)).Outcome);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_switches_follow_the_settings(bool on)
    {
        var settings = new Mock<ISettingsService>();
        settings.Setup(item => item.GetBool(SettingKeys.AiIntakeEnabled)).Returns(on);
        settings.Setup(item => item.GetBool(SettingKeys.AiAssigneeSuggestionEnabled)).Returns(!on);
        settings.Setup(item => item.GetBool(SettingKeys.AiWorkbenchEnabled)).Returns(on);

        var features = new AiFeatures(settings.Object);

        Assert.Equal(on, features.IntakeEnabled);
        Assert.Equal(!on, features.AssigneeSuggestionEnabled);
        Assert.Equal(on, features.WorkbenchEnabled);
    }

    [Fact]
    public async Task Help_is_open_only_for_the_person_it_was_shown_to_until_it_is_used()
    {
        var (host, sut) = await CreateAsync();
        var requestId = await host.RaiseHardwareAsync();
        var id = await sut.ShownAsync(AiInteractionKind.Intake, Ravi, "Gemini", false, null, CancellationToken.None);

        Assert.True(await sut.IsOpenAsync(id, Ravi, AiInteractionKind.Intake, CancellationToken.None));
        Assert.False(await sut.IsOpenAsync(id, Priya, AiInteractionKind.Intake, CancellationToken.None));
        Assert.False(await sut.IsOpenAsync(id, Ravi, AiInteractionKind.AssigneeSuggestion, CancellationToken.None));
        Assert.False(await sut.IsOpenAsync(id + 1, Ravi, AiInteractionKind.Intake, CancellationToken.None));

        await sut.MarkUsedAsync(id, Ravi, AiInteractionKind.Intake, requestId, CancellationToken.None);

        Assert.False(await sut.IsOpenAsync(id, Ravi, AiInteractionKind.Intake, CancellationToken.None));
    }
}
