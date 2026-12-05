using System.ComponentModel.DataAnnotations;

namespace HelpDesk.Api.Infrastructure.Email;

public sealed class SmtpOptions
{
    public const string SectionName = "Smtp";

    [Required]
    public string Host { get; set; } = "localhost";

    [Range(1, 65535)]
    public int Port { get; set; } = 2525;

    [Required]
    [EmailAddress]
    public string From { get; set; } = "helpdesk@helpdesk.local";

    [Required]
    public string FromName { get; set; } = "HelpDesk IT Support";

    public bool UseSsl { get; set; }

    public string? User { get; set; }

    public string? Password { get; set; }
}
