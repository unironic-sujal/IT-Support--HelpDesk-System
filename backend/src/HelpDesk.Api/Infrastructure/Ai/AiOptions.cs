using System.ComponentModel.DataAnnotations;

namespace HelpDesk.Api.Infrastructure.Ai;

public sealed class AiOptions
{
    public const string SectionName = "Ai";

    /// <summary>Name of the registered IAiProvider to use: RuleBased (no key) or Gemini.</summary>
    [Required]
    public string Provider { get; set; } = RuleBasedAiProvider.Name;

    [Range(1, 60)]
    public int TimeoutSeconds { get; set; } = 5;

    /// <summary>
    /// How long the Admin's digest may take. It reads a long list of numbers and many comments and the Admin asks for it and waits, so
    /// it gets more time than the helpers that answer while someone types.
    /// </summary>
    [Range(1, 60)]
    public int DigestTimeoutSeconds { get; set; } = 20;

    /// <summary>
    /// How long one turn of the Assignee's assistant may take. It reads the whole queue and the person waits for the reply, so it
    /// gets more time than the helpers that answer while someone types. A question that needs a second look takes two turns.
    /// </summary>
    [Range(1, 60)]
    public int AssistantTimeoutSeconds { get; set; } = 15;

    /// <summary>
    /// How long one turn of the Admin's assistant may take. It reads the whole help desk and may take several turns to look things up, so
    /// each turn gets as much as the Assignee's assistant. The turns together are limited by <see cref="AdminAssistantBudgetSeconds"/>.
    /// </summary>
    [Range(1, 60)]
    public int AdminAssistantTimeoutSeconds { get; set; } = 15;

    /// <summary>The most time all the turns of one question to the Admin's assistant may take together. After it the basic answer is used.</summary>
    [Range(5, 180)]
    public int AdminAssistantBudgetSeconds { get; set; } = 45;

    /// <summary>Set only through user-secrets or the Ai__ApiKey environment variable. Never in a file.</summary>
    /// <summary>How many AI checks one client may ask for per minute. The browser-facing endpoint is limited because each call may reach a paid provider.</summary>
    [Range(1, 600)]
    public int CheckRateLimitPerMinute { get; set; } = 20;

    public string? ApiKey { get; set; }

    /// <summary>Base address of the provider API. Empty means the provider default.</summary>
    [RegularExpression(@"^$|^https?://\S+$", ErrorMessage = "Endpoint must be empty or an http or https address.")]
    public string? Endpoint { get; set; }

    /// <summary>The model to ask. Empty means the adapter default (gemini-3.5-flash-lite for Gemini).</summary>
    public string? Model { get; set; }
}
