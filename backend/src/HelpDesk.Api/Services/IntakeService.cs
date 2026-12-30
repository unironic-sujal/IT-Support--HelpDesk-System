using System.Globalization;
using System.Text.RegularExpressions;
using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Ai;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

public interface IIntakeService
{
    /// <summary>
    /// One turn of the intake chat: reads the conversation, lets the assistant propose a draft request and the next question,
    /// checks the draft against the sub-category's rules and says what is still missing. Nothing is saved but a count that help
    /// was shown; the Requester raises the request through the normal form.
    /// </summary>
    Task<IntakeAnswerDto> AnswerAsync(int userId, IntakeDto dto, CancellationToken cancellationToken);
}

/// <summary>
/// The model understands the person; this code owns the rules. The proposal is cut down to what the catalog allows (a real
/// sub-category, an asset tag of the right shape, months from 1 to 3, a start date that is not in the past), "what is missing"
/// and "ready" are worked out here and never taken from the model, and a reply that is not plain text or does not ask for what
/// is missing is replaced by the assistant's own question. The conversation is redacted on the way out and restored on the
/// way back, so the draft holds the Requester's real asset tag.
/// </summary>
public sealed partial class IntakeService(AppDbContext db, IAiService ai, IAiFeatures features, IAiInteractionLog log, TimeProvider clock) : IIntakeService
{
    public const string BasicLabel = "Basic assistant";
    public const string AiLabel = "AI suggestion";
    public const string ReadyReply = "Thank you, I have what I need. Check the draft below, then continue in the form to add files and send it.";

    private const int MaximumUserMessages = 10;
    private const int MaximumTitleLength = 150;
    private const int MinimumTitleLength = 5;
    private const int MaximumDescriptionLength = 2000;
    private const int MinimumDescriptionLength = 10;
    private const int MaximumTargetSystemLength = 100;
    private const int MinimumReasonLength = 10;
    private const int MaximumReasonLength = 500;
    private const int MaximumReplyLength = 600;

    public async Task<IntakeAnswerDto> AnswerAsync(int userId, IntakeDto dto, CancellationToken cancellationToken)
    {
        if (!features.IntakeEnabled)
        {
            throw new NotFoundException("The assistant is not available.");
        }

        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var subCategories = await db.SubCategories
            .AsNoTracking()
            .Where(item => item.IsActive)
            .OrderBy(item => item.SortOrder)
            .ToListAsync(cancellationToken);
        var people = await db.Users.AsNoTracking().Where(user => user.IsActive).Select(user => user.FullName).ToListAsync(cancellationToken);

        // What the person wrote, cleaned. Empty messages (only hidden characters) are dropped.
        var conversation = dto.Messages
            .Select(message => (FromUser: string.Equals(message.Role, "user", StringComparison.OrdinalIgnoreCase), Text: AiText.Clean(message.Text)))
            .Where(message => message.Text.Length > 0)
            .ToList();

        if (conversation.Count == 0 || !conversation[^1].FromUser)
        {
            return Answer(IntakeQuestions.Ask(IntakeFields.SubCategory, today, false), false, [Missing(IntakeFields.SubCategory)], EmptyDraft, basic: true, null);
        }

        var session = new AiRedactionSession(people);
        var redacted = conversation.Select(message => new IntakeMessage(message.FromUser, session.Redact(message.Text))).ToList();
        var choices = subCategories
            .Select(item => new IntakeSubCategory(item.Id, item.Name, item.Description, item.AssetTagRule, item.DeviceTypeRule, item.RequiresTargetSystem, item.RequiresVpnDetails))
            .ToList();

        var result = await ai.IntakeTurnAsync(new IntakeRequest(redacted, choices, today), cancellationToken);
        var basic = result.IsFallback || result.Source == RuleBasedAiProvider.Name;
        var userTexts = conversation.Where(message => message.FromUser).Select(message => message.Text).ToList();
        var assistantTexts = conversation.Where(message => !message.FromUser).Select(message => message.Text).ToList();

        var draft = BuildDraft(result.Value, subCategories, session, userTexts, today);
        var chosen = subCategories.FirstOrDefault(item => item.Id == draft.SubCategoryId);
        var missing = FindMissing(draft, chosen);
        var ready = missing.Count == 0;

        var reply = ready
            ? ReadyFor(chosen, userTexts)
            : ChooseReply(Restored(session, result.Value.Reply, MaximumReplyLength), missing, assistantTexts, userTexts.Count, today);

        long? interactionId = null;
        if (dto.InteractionId is { } given && await log.IsOpenAsync(given, userId, AiInteractionKind.Intake, cancellationToken))
        {
            interactionId = given;
        }

        if (ready && interactionId is null)
        {
            interactionId = await log.ShownAsync(AiInteractionKind.Intake, userId, result.Source, result.IsFallback, null, cancellationToken);
        }

        return Answer(reply, ready, missing, draft, basic, interactionId);
    }

    private static IntakeDraftDto EmptyDraft { get; } = new(null, null, null, null, null, null, null, null, null, null);

    private static IntakeAnswerDto Answer(string reply, bool ready, IReadOnlyList<IntakeMissingDto> missing, IntakeDraftDto draft, bool basic, long? interactionId) =>
        new(reply, ready, missing, draft, basic ? "basic" : "ai", basic ? BasicLabel : AiLabel, interactionId);

    private static IntakeMissingDto Missing(string field) => new(field, IntakeQuestions.Label(field));

    /// <summary>
    /// The words that close the chat. Someone who forgot a password is told about the link on the sign-in page: they are signed in here, so
    /// it is usually another password, but when it is this one the link is quicker than a request.
    /// </summary>
    private static string ReadyFor(SubCategory? chosen, List<string> userTexts) =>
        chosen?.Name.Contains("password", StringComparison.OrdinalIgnoreCase) == true && RequesterHowTo.IsForgottenPassword(string.Join(' ', userTexts))
            ? $"{ReadyReply} {IntakeText.OwnPasswordHint}"
            : ReadyReply;

    /// <summary>The model's proposal, cut down to what the catalog allows. Whatever does not pass is left empty.</summary>
    private static IntakeDraftDto BuildDraft(IntakeTurn turn, List<SubCategory> subCategories, AiRedactionSession session, List<string> userTexts, DateOnly today)
    {
        var subCategory = turn.SubCategoryId is { } id ? subCategories.FirstOrDefault(item => item.Id == id) : null;

        // A title or description the model did not give (or gave too short) is made from what the person wrote.
        var title = Restored(session, turn.Title, MaximumTitleLength);
        if (title is null || title.Length < MinimumTitleLength)
        {
            title = userTexts.Count == 0 ? null : IntakeText.FirstSentence(userTexts[0], MaximumTitleLength);
        }

        var description = Restored(session, turn.Description, MaximumDescriptionLength);
        if (description is null || description.Length < MinimumDescriptionLength)
        {
            description = AiText.Clean(string.Join(' ', userTexts), MaximumDescriptionLength);
        }

        string? assetTag = null;
        DeviceType? deviceType = null;
        string? targetSystem = null;
        DateOnly? startDate = null;
        int? months = null;
        string? reason = null;

        if (subCategory is not null)
        {
            if (subCategory.AssetTagRule != FieldRule.Hidden)
            {
                var tag = Restored(session, turn.AssetTag, 100);
                assetTag = tag is not null && AssetTag().IsMatch(tag) ? tag : null;
            }

            if (subCategory.DeviceTypeRule != FieldRule.Hidden
                && Enum.TryParse<DeviceType>(Restored(session, turn.DeviceType, 30), ignoreCase: true, out var device)
                && Enum.IsDefined(device))
            {
                deviceType = device;
            }

            // A model sometimes asks for what the person already said ("my laptop"). When they named exactly one kind of device, use it.
            if (subCategory.DeviceTypeRule != FieldRule.Hidden && deviceType is null)
            {
                deviceType = RuleBasedIntake.SingleDeviceIn(string.Join(' ', userTexts));
            }

            if (subCategory.RequiresTargetSystem)
            {
                var system = Restored(session, turn.TargetSystem, 200);
                targetSystem = system is not null && system.Length <= MaximumTargetSystemLength ? system : null;
            }

            if (subCategory.RequiresVpnDetails)
            {
                if (DateOnly.TryParseExact(Restored(session, turn.VpnStartDate, 30), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) && date >= today)
                {
                    startDate = date;
                }

                months = turn.VpnMonths is >= 1 and <= 3 ? turn.VpnMonths : null;
                var vpnReason = Restored(session, turn.VpnReason, MaximumReasonLength);
                reason = vpnReason is not null && vpnReason.Length >= MinimumReasonLength ? vpnReason : null;
            }
        }

        return new IntakeDraftDto(
            subCategory?.Id,
            subCategory?.Name,
            title is { Length: >= MinimumTitleLength } ? title : null,
            description.Length >= MinimumDescriptionLength ? description : null,
            assetTag,
            deviceType,
            targetSystem,
            startDate,
            months,
            reason);
    }

    /// <summary>What the form would still refuse, in the order the form shows it. Worked out from the catalog's rules only.</summary>
    private static List<IntakeMissingDto> FindMissing(IntakeDraftDto draft, SubCategory? subCategory)
    {
        var missing = new List<IntakeMissingDto>();
        if (subCategory is null)
        {
            missing.Add(Missing(IntakeFields.SubCategory));
        }

        if (draft.Title is null)
        {
            missing.Add(Missing(IntakeFields.Title));
        }

        if (draft.Description is null)
        {
            missing.Add(Missing(IntakeFields.Description));
        }

        if (subCategory is null)
        {
            return missing;
        }

        if (subCategory.AssetTagRule == FieldRule.Required && draft.AssetTag is null)
        {
            missing.Add(Missing(IntakeFields.AssetTag));
        }

        if (subCategory.DeviceTypeRule == FieldRule.Required && draft.DeviceType is null)
        {
            missing.Add(Missing(IntakeFields.DeviceType));
        }

        if (subCategory.RequiresTargetSystem && draft.TargetSystem is null)
        {
            missing.Add(Missing(IntakeFields.TargetSystem));
        }

        if (subCategory.RequiresVpnDetails)
        {
            if (draft.VpnStartDate is null)
            {
                missing.Add(Missing(IntakeFields.VpnStartDate));
            }

            if (draft.VpnDurationMonths is null)
            {
                missing.Add(Missing(IntakeFields.VpnDurationMonths));
            }

            if (draft.VpnReason is null)
            {
                missing.Add(Missing(IntakeFields.VpnReason));
            }
        }

        return missing;
    }

    /// <summary>
    /// The model's reply is used only when it is plain text and asks something. Otherwise the assistant asks for the first missing
    /// detail itself, and when it has already asked for everything twice (or the chat has gone on long enough) it hands over to the form.
    /// </summary>
    private static string ChooseReply(string? modelReply, List<IntakeMissingDto> missing, List<string> assistantTexts, int userMessages, DateOnly today)
    {
        if (userMessages < MaximumUserMessages && modelReply is not null && modelReply.Contains('?'))
        {
            return modelReply;
        }

        if (userMessages < MaximumUserMessages)
        {
            var next = missing.FirstOrDefault(item => IntakeQuestions.TimesAsked(assistantTexts, item.Field) < IntakeQuestions.MaximumAsks);
            if (next is not null)
            {
                return IntakeQuestions.Ask(next.Field, today, userMessages > 0);
            }
        }

        return $"I could not get everything in the chat. You can continue in the form to finish: {string.Join(", ", missing.Select(item => item.Label))}.";
    }

    /// <summary>The model's text with the private details put back, cleaned and capped. Empty is null.</summary>
    private static string? Restored(AiRedactionSession session, string? value, int maximumLength)
    {
        var text = AiText.Clean(session.Restore(value), maximumLength);
        return text.Length == 0 ? null : text;
    }

    [GeneratedRegex("^[A-Za-z0-9-]{3,20}$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex AssetTag();
}
