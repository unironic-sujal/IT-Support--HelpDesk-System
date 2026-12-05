using HelpDesk.Api.Infrastructure.Ai;
using Xunit;

namespace HelpDesk.UnitTests.Infrastructure;

public class RuleBasedAiProviderTests
{
    private readonly RuleBasedAiProvider sut = new();

    [Fact]
    public async Task Summary_keeps_at_most_the_requested_number_of_lines()
    {
        var summary = await sut.SummarizeAsync("First point. Second point. Third point.", 2, CancellationToken.None);

        Assert.Equal(2, summary.Split(Environment.NewLine).Length);
        Assert.DoesNotContain("Third", summary);
    }

    [Fact]
    public async Task Short_reason_needs_improvement()
    {
        var check = await sut.CheckReasonAsync("need vpn", CancellationToken.None);

        Assert.False(check.IsClear);
    }

    [Fact]
    public async Task Detailed_reason_is_clear()
    {
        var check = await sut.CheckReasonAsync(
            "I need VPN access for three months to support the client project from home.",
            CancellationToken.None);

        Assert.True(check.IsClear);
    }
}
