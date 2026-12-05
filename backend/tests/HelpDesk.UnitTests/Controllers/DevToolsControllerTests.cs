using HelpDesk.Api.Controllers;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Ai;
using HelpDesk.Api.Infrastructure.Email;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace HelpDesk.UnitTests.Controllers;

public class DevToolsControllerTests
{
    private static DevToolsController CreateSut(Mock<IEmailService> email) =>
        new(email.Object, Mock.Of<IAiService>(), NullLogger<DevToolsController>.Instance);

    [Fact]
    public async Task SendTestEmail_returns_202_and_sends_one_message()
    {
        var email = new Mock<IEmailService>();

        var result = await CreateSut(email).SendTestEmail(new TestEmailRequest("ravi.requester@helpdesk.local"), CancellationToken.None);

        Assert.IsType<AcceptedResult>(result);
        email.Verify(
            e => e.SendAsync(It.Is<EmailMessage>(m => m.To == "ravi.requester@helpdesk.local"), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task SendTestEmail_returns_502_when_the_mail_server_fails()
    {
        var email = new Mock<IEmailService>();
        email
            .Setup(e => e.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("smtp down"));

        var result = await CreateSut(email).SendTestEmail(new TestEmailRequest("ravi.requester@helpdesk.local"), CancellationToken.None);

        var problem = Assert.IsType<ObjectResult>(result);
        Assert.Equal(502, problem.StatusCode);
    }
}
