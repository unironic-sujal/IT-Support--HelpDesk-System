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
            .Setup(p => p.SummarizeAsync(It.IsAny<AiRequest>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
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
            .Setup(p => p.SummarizeAsync(It.IsAny<AiRequest>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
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
            .Setup(p => p.SummarizeAsync(It.IsAny<AiRequest>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Returns(async (AiRequest _, int _, CancellationToken token) =>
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
    public async Task A_provider_only_receives_the_cleaned_text_and_the_sub_category()
    {
        var provider = ProviderReturning("Needs VPN.");
        AiRequest? seen = null;
        provider
            .Setup(p => p.SummarizeAsync(It.IsAny<AiRequest>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Callback((AiRequest request, int _, CancellationToken _) => seen = request)
            .ReturnsAsync("Needs VPN.");

        await CreateSut(provider).SummarizeAsync("Need\u200B VPN\u0000   today.", 2, "  VPN Access ");

        Assert.Equal(new AiRequest("Need VPN today.", "VPN Access"), seen);
    }

    [Fact]
    public async Task A_summary_with_more_lines_than_allowed_is_rejected()
    {
        var result = await CreateSut(ProviderReturning("One.\nTwo.\nThree.")).SummarizeAsync(SampleText, 2);

        Assert.True(result.IsFallback);
    }

    [Fact]
    public async Task A_summary_that_is_too_long_is_rejected()
    {
        var result = await CreateSut(ProviderReturning(new string('a', 501))).SummarizeAsync(SampleText, 2);

        Assert.True(result.IsFallback);
    }

    [Fact]
    public async Task A_check_with_a_tip_that_holds_markup_is_rejected()
    {
        var provider = new Mock<IAiProvider>();
        provider
            .Setup(p => p.CheckReasonAsync(It.IsAny<AiRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ReasonCheck(true, "<img src=x onerror=alert(1)>"));

        var result = await CreateSut(provider).CheckReasonAsync(SampleText);

        Assert.True(result.IsFallback);
        Assert.DoesNotContain("<img", result.Value.Tip);
    }

    [Fact]
    public async Task A_check_with_an_empty_tip_is_rejected()
    {
        var provider = new Mock<IAiProvider>();
        provider
            .Setup(p => p.CheckReasonAsync(It.IsAny<AiRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ReasonCheck(true, "  "));

        Assert.True((await CreateSut(provider).CheckReasonAsync(SampleText)).IsFallback);
    }

    [Fact]
    public async Task A_valid_check_is_returned_as_the_provider_answered()
    {
        var provider = new Mock<IAiProvider>();
        provider
            .Setup(p => p.CheckReasonAsync(It.IsAny<AiRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ReasonCheck(false, "Say which system you need."));

        var result = await CreateSut(provider).CheckReasonAsync(SampleText, "VPN Access");

        Assert.False(result.IsFallback);
        Assert.Equal(new ReasonCheck(false, "Say which system you need."), result.Value);
    }

    [Fact]
    public async Task A_failure_is_logged_without_the_request_text()
    {
        var provider = new Mock<IAiProvider>();
        provider
            .Setup(p => p.SummarizeAsync(It.IsAny<AiRequest>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("secret-reason-text leaked here"));
        var logger = new CapturingLogger<AiService>();
        var services = new ServiceCollection();
        services.AddKeyedSingleton<IAiProvider>("Test", provider.Object);
        var sut = new AiService(new RuleBasedAiProvider(), services.BuildServiceProvider(), Options.Create(new AiOptions { Provider = "Test" }), logger);

        await sut.SummarizeAsync("secret-reason-text", 2);

        Assert.NotEmpty(logger.Messages);
        Assert.All(logger.Messages, message => Assert.DoesNotContain("secret-reason-text", message));
    }

    [Fact]
    public async Task A_provider_failure_logs_the_reason_it_gave_and_still_not_the_text()
    {
        var provider = new Mock<IAiProvider>();
        provider
            .Setup(p => p.SummarizeAsync(It.IsAny<AiRequest>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new AiProviderException("The Gemini API answered 429."));
        var logger = new CapturingLogger<AiService>();
        var services = new ServiceCollection();
        services.AddKeyedSingleton<IAiProvider>("Test", provider.Object);
        var sut = new AiService(new RuleBasedAiProvider(), services.BuildServiceProvider(), Options.Create(new AiOptions { Provider = "Test" }), logger);

        await sut.SummarizeAsync("secret-reason-text", 2);

        Assert.Contains(logger.Messages, message => message.Contains("answered 429"));
        Assert.All(logger.Messages, message => Assert.DoesNotContain("secret-reason-text", message));
    }

    private sealed class CapturingLogger<T> : Microsoft.Extensions.Logging.ILogger<T>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception) + " " + exception?.Message);
    }

    [Fact]
    public async Task Cancellation_requested_by_the_caller_is_not_swallowed()
    {
        var provider = new Mock<IAiProvider>();
        provider
            .Setup(p => p.SummarizeAsync(It.IsAny<AiRequest>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException());
        using var source = new CancellationTokenSource();
        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            CreateSut(provider).SummarizeAsync(SampleText, 2, null, source.Token));
    }
}
