using System.ComponentModel.DataAnnotations;

namespace HelpDesk.Api.Infrastructure.Email;

public sealed class NotificationOptions
{
    public const string SectionName = "Notifications";

    /// <summary>Where the web app is served. Emails link to {PublicBaseUrl}/requests/{id}.</summary>
    [Required]
    [Url]
    public string PublicBaseUrl { get; set; } = "http://localhost:8080";
}
