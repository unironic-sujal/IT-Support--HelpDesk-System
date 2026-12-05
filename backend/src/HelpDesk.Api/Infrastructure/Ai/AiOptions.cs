using System.ComponentModel.DataAnnotations;

namespace HelpDesk.Api.Infrastructure.Ai;

public sealed class AiOptions
{
    public const string SectionName = "Ai";

    /// <summary>Name of the registered IAiProvider to use. RuleBased needs no key.</summary>
    [Required]
    public string Provider { get; set; } = RuleBasedAiProvider.Name;

    [Range(1, 60)]
    public int TimeoutSeconds { get; set; } = 5;

    /// <summary>Set only through user-secrets or the Ai__ApiKey environment variable. Never in a file.</summary>
    public string? ApiKey { get; set; }

    public string? Endpoint { get; set; }

    public string? Model { get; set; }
}
