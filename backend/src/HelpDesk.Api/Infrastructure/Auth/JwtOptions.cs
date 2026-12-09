using System.ComponentModel.DataAnnotations;

namespace HelpDesk.Api.Infrastructure.Auth;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    [Required]
    public string Issuer { get; set; } = "HelpDesk.Api";

    [Required]
    public string Audience { get; set; } = "HelpDesk.Web";

    /// <summary>Set only through user-secrets or the Jwt__SigningKey environment variable. At least 32 characters.</summary>
    [Required]
    [MinLength(32)]
    public string SigningKey { get; set; } = string.Empty;
}
