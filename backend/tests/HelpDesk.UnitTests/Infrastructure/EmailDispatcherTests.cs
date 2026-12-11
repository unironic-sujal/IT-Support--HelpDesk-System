using HelpDesk.Api.Infrastructure.Email;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace HelpDesk.UnitTests.Infrastructure;

public class EmailDispatcherTests
{
    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception));
    }

    private static OutboundEmail Email(string name, int recipient, string body = "the body") =>
        new(new EmailMessage($"{recipient}@helpdesk.local", $"[IT-000001] {name}", body), name, "IT-000001", recipient);

    [Fact]
    public async Task A_failed_email_is_logged_without_its_body_and_the_next_ones_are_still_sent()
    {
        var sent = new List<string>();
        var service = new Mock<IEmailService>();
        service
            .Setup(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Returns((EmailMessage message, CancellationToken _) =>
            {
                if (message.To.StartsWith("2@", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("The mail server refused the message.");
                }

                sent.Add(message.To);
                return Task.CompletedTask;
            });

        var logger = new CapturingLogger<EmailDispatcher>();
        var outbox = new ChannelEmailOutbox(NullLogger<ChannelEmailOutbox>.Instance);
        var dispatcher = new EmailDispatcher(outbox, service.Object, logger);

        outbox.Enqueue(Email("Created", 1));
        outbox.Enqueue(Email("Assigned", 2, "SECRET-BODY-TEXT"));
        outbox.Enqueue(Email("StatusChanged", 3));

        await dispatcher.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => sent.Count == 2);
        await dispatcher.StopAsync(CancellationToken.None);

        Assert.Equal(new[] { "1@helpdesk.local", "3@helpdesk.local" }, sent);
        var warning = Assert.Single(logger.Messages);
        Assert.Contains("Assigned", warning);
        Assert.Contains("IT-000001", warning);
        Assert.Contains("user 2", warning);
        Assert.DoesNotContain("SECRET-BODY-TEXT", warning);
    }

    [Fact]
    public async Task Queueing_an_email_never_waits_for_the_mail_server()
    {
        var gate = new TaskCompletionSource();
        var service = new Mock<IEmailService>();
        service.Setup(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>())).Returns(gate.Task);

        var outbox = new ChannelEmailOutbox(NullLogger<ChannelEmailOutbox>.Instance);
        var dispatcher = new EmailDispatcher(outbox, service.Object, NullLogger<EmailDispatcher>.Instance);
        await dispatcher.StartAsync(CancellationToken.None);

        outbox.Enqueue(Email("Created", 1));
        outbox.Enqueue(Email("Created", 2));

        service.Verify(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.AtMost(1));
        gate.SetResult();
        await dispatcher.StopAsync(CancellationToken.None);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 200 && !condition(); attempt++)
        {
            await Task.Delay(25);
        }

        Assert.True(condition(), "The condition was not met in time.");
    }
}
