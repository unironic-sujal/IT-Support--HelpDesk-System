using HelpDesk.Api.Services.Notifications;
using Xunit;

namespace HelpDesk.UnitTests.Services.Notifications;

public class EmailTemplateTests
{
    private static readonly EmailContent Sample = new(
        "[IT-000012] Your request was resolved",
        "Your request was resolved",
        "Support marked your request as resolved.",
        [("Reference", "IT-000012"), ("Title", "Dock <b>broken</b>"), ("Status", "Resolved")],
        "View request",
        "https://helpdesk.test/requests/12?a=1&b=2",
        ("Resolution", "Replaced the dock & cable."));

    [Fact]
    public void The_html_shows_every_fact_the_quote_and_a_button_with_an_encoded_link()
    {
        var message = EmailTemplate.Render("ravi@helpdesk.local", Sample);

        Assert.Equal("ravi@helpdesk.local", message.To);
        Assert.Contains("IT-000012", message.HtmlBody);
        Assert.Contains("Dock &lt;b&gt;broken&lt;/b&gt;", message.HtmlBody);
        Assert.DoesNotContain("<b>broken</b>", message.HtmlBody);
        Assert.Contains("Replaced the dock &amp; cable.", message.HtmlBody);
        Assert.Contains("href=\"https://helpdesk.test/requests/12?a=1&amp;b=2\"", message.HtmlBody);
        Assert.Contains("You need to sign in", message.HtmlBody);
    }

    [Fact]
    public void The_plain_text_copy_has_the_same_facts_and_the_plain_link()
    {
        var message = EmailTemplate.Render("ravi@helpdesk.local", Sample);

        Assert.Contains("Reference: IT-000012", message.TextBody);
        Assert.Contains("Resolution:", message.TextBody);
        Assert.Contains("Replaced the dock & cable.", message.TextBody);
        Assert.Contains("View request: https://helpdesk.test/requests/12?a=1&b=2", message.TextBody);
    }
}
