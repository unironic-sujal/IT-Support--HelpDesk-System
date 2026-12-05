using HelpDesk.Api.Infrastructure.Ai;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace HelpDesk.UnitTests.Infrastructure;

public class AiServiceTests
{
    private const string SampleText = "Need VPN for the client project. Starting Monday.";

    private static AiService CreateSut(Mock<IAiProvider>? provider, string providerName = "Test", int timeoutSeconds = 5)
    {
        var services = new ServiceCollection();
        if (provider is not null)
        {
            services.AddKeyedSingleton<IAiProvider>(providerName, provider.Object);
        }

        var options = Options.Create(new AiOptions { Provider = providerName, TimeoutSeconds = timeoutSeconds });
        return new AiService(new RuleBasedAiProvider(), services.BuildServiceProvider(), options, NullLogger<AiService>.Instance);
    }

    private static Mock<IAiProvider> ProviderReturning(string summary)
    {
        var provider = new Mock<IAiProvider>();
        provider
            .Setup(p => p.SummarizeAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(summary);
        return provider;
    }

    [Fact]
    public async Task Valid_provider_output_is_returned_and_not_marked_as_fallback()
    {
        var result = await CreateSut(ProviderReturning("Needs VPN for a client project.")).SummarizeAsync(SampleText, 2);

        Assert.False(result.IsFallback);
        Assert.Equal("Test", result.Source);
        Assert.Equal("Needs VPN for a client project.", result.Value);
    }

    [Fact]
    public async Task Provider_exception_uses_the_rule_based_fallback()
    {
        var provider = new Mock<IAiProvider>();
        provider
            .Setup(p => p.SummarizeAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("boom"));

        var result = await CreateSut(provider).SummarizeAsync(SampleText, 2);

        Assert.True(result.IsFallback);
        Assert.Equal(RuleBasedAiProvider.Name, result.Source);
        Assert.False(string.IsNullOrWhiteSpace(result.Value));
    }

    [Fact]
    public async Task Provider_that_exceeds_the_timeout_uses_the_fallback()
    {
        var provider = new Mock<IAiProvider>();
        provider
            .Setup(p => p.SummarizeAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Returns(async (string _, int _, CancellationToken token) =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return "never";
            });

        var result = await CreateSut(provider, timeoutSeconds: 1).SummarizeAsync(SampleText, 2);

        Assert.True(result.IsFallback);
    }

    [Fact]
    public async Task Output_containing_markup_is_rejected_and_the_fallback_is_used()
    {
        var result = await CreateSut(ProviderReturning("<script>alert(1)</script>")).SummarizeAsync(SampleText, 2);

        Assert.True(result.IsFallback);
        Assert.DoesNotContain("<script>", result.Value);
    }

    [Fact]
    public async Task Unknown_provider_name_uses_the_fallback()
    {
        var result = await CreateSut(null, "DoesNotExist").SummarizeAsync(SampleText, 2);

        Assert.True(result.IsFallback);
    }

    [Fact]
    public async Task Cancellation_requested_by_the_caller_is_not_swallowed()
    {
        var provider = new Mock<IAiProvider>();
        provider
            .Setup(p => p.SummarizeAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException());
        using var source = new CancellationTokenSource();
        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            CreateSut(provider).SummarizeAsync(SampleText, 2, source.Token));
    }
}
