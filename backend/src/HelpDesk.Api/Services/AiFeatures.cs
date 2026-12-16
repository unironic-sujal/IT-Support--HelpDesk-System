using HelpDesk.Api.Domain.Constants;

namespace HelpDesk.Api.Services;

/// <summary>
/// Which AI features are switched on. The switches are settings (<c>Ai.IntakeEnabled</c>, <c>Ai.AssigneeSuggestionEnabled</c>,
/// <c>Ai.WorkbenchEnabled</c>, <c>Ai.DigestEnabled</c>, <c>Ai.AssistantEnabled</c>, <c>Ai.RequesterAssistantEnabled</c>, <c>Ai.AdminAssistantEnabled</c>);
/// like every setting they are read when the API starts. A feature that is off has no entry point on screen and its
/// endpoint answers 404.
/// </summary>
public interface IAiFeatures
{
    bool IntakeEnabled { get; }

    bool AssigneeSuggestionEnabled { get; }

    /// <summary>The help Assignees and Admins get on a request: for now the suggested priority.</summary>
    bool WorkbenchEnabled { get; }

    /// <summary>The Admin's written digest of the last days.</summary>
    bool DigestEnabled { get; }

    /// <summary>The Assignee's assistant: a chat that answers questions about their own queue.</summary>
    bool AssistantEnabled { get; }

    /// <summary>The Requester's assistant: a chat that answers questions about their own requests and the help desk.</summary>
    bool RequesterAssistantEnabled { get; }

    /// <summary>The Admin's assistant: a chat that knows the whole help desk, answers questions about it and sends the Admin to the right screen. It only reads.</summary>
    bool AdminAssistantEnabled { get; }
}

public sealed class AiFeatures(ISettingsService settings) : IAiFeatures
{
    public bool IntakeEnabled => settings.GetBool(SettingKeys.AiIntakeEnabled);

    public bool AssigneeSuggestionEnabled => settings.GetBool(SettingKeys.AiAssigneeSuggestionEnabled);

    public bool WorkbenchEnabled => settings.GetBool(SettingKeys.AiWorkbenchEnabled);

    public bool DigestEnabled => settings.GetBool(SettingKeys.AiDigestEnabled);

    public bool AssistantEnabled => settings.GetBool(SettingKeys.AiAssistantEnabled);

    public bool RequesterAssistantEnabled => settings.GetBool(SettingKeys.AiRequesterAssistantEnabled);

    public bool AdminAssistantEnabled => settings.GetBool(SettingKeys.AiAdminAssistantEnabled);
}
