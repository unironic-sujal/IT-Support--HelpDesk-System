using System.Net;
using System.Text;
using HelpDesk.Api.Infrastructure.Email;

namespace HelpDesk.Api.Services.Notifications;

/// <summary>What an email says. Everything here is plain text; the template encodes it for HTML.</summary>
public sealed record EmailContent(
    string Subject,
    string Heading,
    string Intro,
    IReadOnlyList<(string Label, string Value)> Facts,
    string ButtonLabel,
    string Link,
    (string Label, string Text)? Quote = null,
    string? Footer = null);

/// <summary>
/// The one look of every email: a plum header bar, a heading, a few facts, an optional quote and a button
/// (US-13.2 AC6). Styles are inline and the layout is a table, because mail programs ignore most other CSS.
/// A plain-text copy goes along for programs that do not show HTML.
/// </summary>
public static class EmailTemplate
{
    private const string Plum = "#5300B7";

    /// <summary>What the foot of an email says when the content has no line of its own.</summary>
    private const string DefaultFooter = "You need to sign in to see the request.";

    public static EmailMessage Render(string to, EmailContent content)
    {
        return new EmailMessage(to, content.Subject, Html(content), Text(content));
    }

    private static string Html(EmailContent content)
    {
        var facts = new StringBuilder();
        foreach (var (label, value) in content.Facts)
        {
            facts.Append(
                $"<tr><td style=\"padding:6px 16px 6px 0;color:#5f5a6b;font-size:14px;white-space:nowrap;vertical-align:top\">{Encode(label)}</td>" +
                $"<td style=\"padding:6px 0;color:#1b1a1f;font-size:14px;font-weight:600\">{Encode(value)}</td></tr>");
        }

        var quote = string.Empty;
        if (content.Quote is { } q)
        {
            quote =
                "<div style=\"margin:20px 0 0;padding:12px 16px;border-left:4px solid " + Plum + ";background:#f4f0fa;border-radius:4px\">" +
                $"<div style=\"font-size:12px;color:#5f5a6b;margin-bottom:4px\">{Encode(q.Label)}</div>" +
                $"<div style=\"font-size:14px;color:#1b1a1f;white-space:pre-line\">{Encode(q.Text)}</div></div>";
        }

        return
            "<!DOCTYPE html><html><body style=\"margin:0;padding:24px;background:#f7f5fa;font-family:Segoe UI,Arial,sans-serif\">" +
            "<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\"><tr><td align=\"center\">" +
            "<table role=\"presentation\" width=\"560\" cellpadding=\"0\" cellspacing=\"0\" style=\"max-width:560px;background:#ffffff;border:1px solid #e1dce8;border-radius:12px;overflow:hidden\">" +
            $"<tr><td style=\"background:{Plum};padding:16px 24px;color:#ffffff;font-size:16px;font-weight:700\">HelpDesk IT Support</td></tr>" +
            "<tr><td style=\"padding:24px\">" +
            $"<h1 style=\"margin:0 0 8px;font-size:20px;color:#1b1a1f\">{Encode(content.Heading)}</h1>" +
            $"<p style=\"margin:0 0 16px;font-size:14px;line-height:1.5;color:#3d3a45\">{Encode(content.Intro)}</p>" +
            $"<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\">{facts}</table>" +
            quote +
            $"<p style=\"margin:24px 0 0\"><a href=\"{Encode(content.Link)}\" style=\"display:inline-block;background:{Plum};color:#ffffff;text-decoration:none;font-weight:600;font-size:14px;padding:10px 20px;border-radius:999px\">{Encode(content.ButtonLabel)}</a></p>" +
            $"<p style=\"margin:16px 0 0;font-size:12px;color:#7a7585\">{Encode(content.Footer ?? DefaultFooter)}</p>" +
            "</td></tr></table></td></tr></table></body></html>";
    }

    private static string Text(EmailContent content)
    {
        var text = new StringBuilder();
        text.AppendLine(content.Heading).AppendLine().AppendLine(content.Intro).AppendLine();
        foreach (var (label, value) in content.Facts)
        {
            text.AppendLine($"{label}: {value}");
        }

        if (content.Quote is { } q)
        {
            text.AppendLine().AppendLine($"{q.Label}:").AppendLine(q.Text);
        }

        text.AppendLine().AppendLine($"{content.ButtonLabel}: {content.Link}").AppendLine(content.Footer ?? DefaultFooter);
        return text.ToString();
    }

    private static string Encode(string value) => WebUtility.HtmlEncode(value);
}
