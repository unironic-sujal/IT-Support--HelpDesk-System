using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using FluentValidation;
using FluentValidation.Results;
using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Ai;
using HelpDesk.Api.Services.Workflow;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HelpDesk.Api.Services;

public interface IAdminAssistantService
{
    /// <summary>
    /// One question to the Admin's assistant. It only reads: it answers from facts the code worked out and looks the code carried out for it,
    /// and sends the Admin to the screens where things are done. 404 when the assistant is switched off.
    /// </summary>
    Task<AdminAssistantAnswerDto> AskAsync(int actorId, AssistantAskDto dto, CancellationToken cancellationToken);

    /// <summary>What needs the Admin's attention right now, found by the help desk's own rules. 404 when the assistant is switched off.</summary>
    Task<IReadOnlyList<AdminAttentionDto>> AttentionAsync(int utcOffsetMinutes, CancellationToken cancellationToken);
}

/// <summary>
/// The Admin's assistant. The code builds the picture of the whole help desk (counts, staff, routing gaps, what needs attention) and the model
/// reads it. When that is not enough the model asks for a look at more (a list of requests, one request's thread, a person, the routing, the
/// report, the audit log...), the code carries the look out and hands back the facts, and the model may ask again, a few times at most. Every
/// request and person is a token and every free text is redacted before a model sees it. The answer is used only when everything it names is
/// something the model was given; otherwise the basic answer, written from the same facts, takes its place. The real names and references are put
/// back afterwards, the cards and links under an answer are built by the code, and nothing here can change anything.
/// </summary>
public sealed class AdminAssistantService(
    AppDbContext db,
    IAiService ai,
    IAiFeatures features,
    IAiInteractionLog log,
    ISettingsService settings,
    AdminAssistantTools tools,
    TimeProvider clock,
    IOptions<AiOptions> options) : IAdminAssistantService
{
    public const string OffTopicReply = "I can help with the whole help desk: its requests, people, workload, routing, approvals, reports, audit log and how things work. Ask me about those, for example what needs your attention first.";
    public const string BasicLabel = "Basic answer";
    public const string AiLabel = "AI answer";
    public const int MostMentioned = 12;
    public const int MostStaff = 40;
    private const int MostUsers = 3000;
    private const int MaxOffsetMinutes = 840;

    public async Task<AdminAssistantAnswerDto> AskAsync(int actorId, AssistantAskDto dto, CancellationToken cancellationToken)
    {
        if (!features.AdminAssistantEnabled)
        {
            throw new NotFoundException("The assistant is not available.");
        }

        var now = clock.GetUtcNow();
        var offset = Offset(dto.UtcOffsetMinutes);
        var asked = dto.Messages.Where(message => !string.IsNullOrWhiteSpace(message.Text)).TakeLast(AiService.MaxAssistantMessages).ToList();

        var (context, people) = await NewContextAsync(offset, cancellationToken);
        var picture = await AdminPictureLoader.LoadAsync(db, settings, now, offset, cancellationToken);
        var overview = BuildOverview(picture, context, now, offset);

        await RegisterMentionsAsync(context, asked.Select(message => message.Text), now, cancellationToken);
        var messages = asked
            .Select(message => new AssistantMessage(message.FromUser, Prepare(context, people, message.Text, message.FromUser ? AiService.MaxAssistantQuestionLength : AdminChecks.MaxShownLength)))
            .ToList();

        var results = new List<AdminToolResult>();
        var watch = Stopwatch.StartNew();
        var budget = TimeSpan.FromSeconds(options.Value.AdminAssistantBudgetSeconds);
        var round = 1;
        var looks = 0;
        AiResult<AdminTurn> result;

        while (true)
        {
            result = await ai.AssistAdminAsync(new AdminAssistRequest(messages, overview, [.. results], round, AdminTools.MaxRounds), cancellationToken);
            var turn = result.Value;

            // The basic answer is final, and so is an answer, a refusal or a model that has run out of rounds or time.
            if (result.IsFallback || result.Source == RuleBasedAiProvider.Name || !turn.OnTopic || turn.Answer is not null)
            {
                break;
            }

            foreach (var call in turn.Tools.Take(AdminTools.MaxLooksPerRound))
            {
                if (looks >= AdminTools.MaxLooks)
                {
                    break;
                }

                results.Add(await tools.RunAsync(call, context, now, cancellationToken));
                looks++;
            }

            // Out of looks or time: the next round is the last, so the model has to answer with what it has.
            round = looks >= AdminTools.MaxLooks || watch.Elapsed > budget ? AdminTools.MaxRounds : Math.Min(round + 1, AdminTools.MaxRounds);
        }

        var isBasic = result.IsFallback || result.Source == RuleBasedAiProvider.Name;
        await log.ShownAsync(AiInteractionKind.Assistant, actorId, result.Source, isBasic, null, cancellationToken);
        var source = isBasic ? "basic" : "ai";
        var label = isBasic ? BasicLabel : AiLabel;
        var final = result.Value;

        if (!final.OnTopic || string.IsNullOrWhiteSpace(final.Answer))
        {
            return new AdminAssistantAnswerDto(OffTopicReply, [], [], [], source, label, false);
        }

        var cards = final.References
            .Concat(AssistantChecks.HandlesIn(final.Answer))
            .Where(context.Requests.ContainsKey)
            .Distinct(StringComparer.Ordinal)
            .Take(AdminChecks.MaxReferences)
            .Select(handle => context.Requests[handle])
            .Select(seen => new AssistantRequestCardDto(seen.Id, seen.Reference, seen.Title, seen.Status, seen.Priority.ToString(), seen.Sla.ToString(), seen.DueText))
            .ToList();

        var links = ResolveLinks(final.Links, context);
        var looked = isBasic ? new List<string>() : results.Select(item => context.Finish(item.Asked)).Distinct(StringComparer.Ordinal).ToList();

        return new AdminAssistantAnswerDto(Shown(context.Finish(final.Answer)), cards, links, looked, source, label, true);
    }

    public async Task<IReadOnlyList<AdminAttentionDto>> AttentionAsync(int utcOffsetMinutes, CancellationToken cancellationToken)
    {
        if (!features.AdminAssistantEnabled)
        {
            throw new NotFoundException("The assistant is not available.");
        }

        // The question is refused for a time zone that is not one (see AssistantAskDtoValidator); the list is asked the same way.
        if (utcOffsetMinutes is < -MaxOffsetMinutes or > MaxOffsetMinutes)
        {
            throw new ValidationException([new ValidationFailure(nameof(utcOffsetMinutes), "The time zone is not valid.")]);
        }

        var now = clock.GetUtcNow();
        var offset = Offset(utcOffsetMinutes);
        var (context, _) = await NewContextAsync(offset, cancellationToken);
        var picture = await AdminPictureLoader.LoadAsync(db, settings, now, offset, cancellationToken);

        return AdminAttentionRules.Build(picture, now, person => context.Person(person.Id, person.Name))
            .Select(item => new AdminAttentionDto(item.Severity, context.Finish(item.Text), item.Link is null ? null : ResolveLinks([item.Link], context).FirstOrDefault()))
            .ToList();
    }

    /// <summary>Names put back make a text longer. The chat takes at most this much of an answer when it is sent back, so a longer one is cut.</summary>
    private static string Shown(string text) =>
        text.Length <= AdminChecks.MaxShownLength ? text : string.Concat(text.AsSpan(0, AdminChecks.MaxShownLength - 1).TrimEnd(), "…");

    private static TimeSpan Offset(int minutes) => TimeSpan.FromMinutes(Math.Clamp(minutes, -MaxOffsetMinutes, MaxOffsetMinutes));

    private sealed record Person(int Id, string Name);

    private async Task<(AdminAssistantContext Context, List<Person> People)> NewContextAsync(TimeSpan offset, CancellationToken cancellationToken)
    {
        var people = await db.Users.AsNoTracking().OrderBy(user => user.Id).Take(MostUsers).Select(user => new Person(user.Id, user.FullName)).ToListAsync(cancellationToken);
        var subCategories = await db.SubCategories.AsNoTracking().Where(sub => sub.IsActive).OrderBy(sub => sub.SortOrder).Select(sub => new { sub.Id, sub.Name }).ToListAsync(cancellationToken);
        return (new AdminAssistantContext(people.Select(person => person.Name), subCategories.Select(sub => (sub.Id, sub.Name)), offset), people);
    }

    private AdminOverview BuildOverview(AdminPicture picture, AdminAssistantContext context, DateTimeOffset now, TimeSpan offset)
    {
        var staff = picture.Staff
            .Take(MostStaff)
            .Select(person => new AdminStaffFacts(
                context.Person(person.Id, person.Name),
                person.Role,
                person.Active,
                person.Available,
                person.Open,
                person.Overdue,
                person.AtRisk,
                person.WaitingForRequester,
                person.ResolvedLast30Days,
                person.AverageRating,
                person.Ratings,
                person.SubCategories,
                person.RequesterReplied))
            .ToList();

        var gaps = picture.SubCategories
            .Where(sub => sub.Open > 0 || sub.Available == 0)
            .Select(sub => new AdminGapFacts(sub.Name, sub.Open, sub.Unassigned, sub.Linked, sub.Available))
            .ToList();

        var attention = AdminAttentionRules.Build(picture, now, person => context.Person(person.Id, person.Name));
        var local = now + offset;

        return new AdminOverview(
            AssistantService.Local(now, offset),
            local.ToString("dddd d MMMM yyyy", CultureInfo.InvariantCulture),
            $"Times are in the Admin's local time (UTC{(offset < TimeSpan.Zero ? "-" : "+")}{Math.Abs(offset.Hours):00}:{Math.Abs(offset.Minutes):00}).",
            picture.Counts,
            staff,
            gaps,
            attention,
            Enum.GetValues<Priority>().Select(priority => $"{priority} {AssistantAttention.Duration(settings.GetSlaTargetMinutes(priority))}").ToList(),
            context.SubCategoryNames.OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToList());
    }

    /// <summary>A reference the Admin typed (or an earlier answer showed) becomes a token when it is a real request, so the model can look at it.</summary>
    private async Task RegisterMentionsAsync(AdminAssistantContext context, IEnumerable<string> texts, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var references = texts
            .SelectMany(text => AssistantService.ReferencePattern().Matches(text).Select(match => match.Value.ToUpperInvariant()))
            .Distinct()
            .Take(MostMentioned)
            .ToList();
        if (references.Count == 0)
        {
            return;
        }

        var found = await db.Requests.AsNoTracking()
            .Include(request => request.SubCategory)
            .Where(request => references.Contains(request.Reference))
            .ToListAsync(cancellationToken);

        var atRiskPercent = settings.GetInt(SettingKeys.SlaAtRiskPercent);
        foreach (var request in found)
        {
            var sla = SlaCalculator.Evaluate(request, now, atRiskPercent);
            var minutes = sla.State is SlaState.Paused ? (int?)null : sla.RemainingMinutes;
            context.Request(request, sla, request.Status == RequestStatus.Resolved ? "resolved" : AssistantService.DueText(sla, minutes));
        }
    }

    /// <summary>
    /// Gets a message ready for a model: known references become tokens, the names of people become their placeholders (the full name, or
    /// the first name when only one person has it), then private details are removed.
    /// </summary>
    private static string Prepare(AdminAssistantContext context, List<Person> people, string text, int length)
    {
        var withReferences = AssistantService.ReferencePattern().Replace(text, match =>
            context.Requests.FirstOrDefault(pair => string.Equals(pair.Value.Reference, match.Value, StringComparison.OrdinalIgnoreCase)) is { Key: not null } found ? found.Key : match.Value);

        var named = withReferences;
        foreach (var person in people.Where(person => person.Name.Length >= 3).OrderByDescending(person => person.Name.Length))
        {
            if (named.Contains(person.Name, StringComparison.OrdinalIgnoreCase))
            {
                named = Word(person.Name).Replace(named, context.Person(person.Id, person.Name));
            }
        }

        var firstNames = people
            .Select(person => (Person: person, First: person.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? string.Empty))
            .Where(item => item.First.Length >= 3)
            .GroupBy(item => item.First, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() == 1);
        foreach (var group in firstNames)
        {
            if (named.Contains(group.Key, StringComparison.OrdinalIgnoreCase))
            {
                var person = group.Single().Person;
                named = Word(group.Key).Replace(named, context.Person(person.Id, person.Name));
            }
        }

        return context.Session.Redact(named, length);
    }

    private static Regex Word(string text) =>
        new($@"(?<![\p{{L}}\p{{N}}\[]){Regex.Escape(text)}(?![\p{{L}}\p{{N}}\]])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    // ---------------------------------------------------------------- links

    private static IReadOnlyList<AdminLinkDto> ResolveLinks(IEnumerable<AdminLink> links, AdminAssistantContext context)
    {
        var resolved = new List<AdminLinkDto>();
        foreach (var link in links)
        {
            if (!AdminLinks.IsValid(link, context.Requests.ContainsKey, token => context.People.ContainsKey(token), name => context.SubCategoryId(name) is not null))
            {
                continue;
            }

            var dto = Build(link, context);
            if (dto is not null && !resolved.Any(item => item.Path == dto.Path && item.Query.OrderBy(pair => pair.Key).SequenceEqual(dto.Query.OrderBy(pair => pair.Key))))
            {
                resolved.Add(dto);
            }

            if (resolved.Count == AdminLinks.MaxLinks)
            {
                break;
            }
        }

        return resolved;
    }

    private static AdminLinkDto? Build(AdminLink link, AdminAssistantContext context)
    {
        var title = AdminLinks.Title(link.Screen);
        if (link.Screen == AdminLinks.Request)
        {
            var seen = context.Requests[link.Request!];
            return new AdminLinkDto($"Open {seen.Reference}", $"/requests/{seen.Id.ToString(CultureInfo.InvariantCulture)}", new Dictionary<string, string>());
        }

        var query = new Dictionary<string, string>(StringComparer.Ordinal);
        var parts = new List<string>();
        foreach (var (name, value) in link.Filters.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            switch (name)
            {
                case "assignee":
                    query["assigneeId"] = context.People[value].ToString(CultureInfo.InvariantCulture);
                    parts.Add(context.Finish(value));
                    break;
                case "subCategory":
                    query["subCategoryId"] = context.SubCategoryId(value)!.Value.ToString(CultureInfo.InvariantCulture);
                    parts.Add(value);
                    break;
                case "search":
                    // The screens search by name and reference too, so a token becomes the real one.
                    query[name] = context.Finish(value);
                    parts.Add($"\"{query[name]}\"");
                    break;
                case "createdFrom":
                case "createdTo":
                    query[name] = value;
                    parts.Add($"created {(name == "createdFrom" ? "from" : "to")} {value}");
                    break;
                case "status" when value == nameof(RequestStatus.BlockedWaitingForApproval):
                    query[name] = value;
                    parts.Add("on hold");
                    break;
                default:
                    query[name] = value;
                    parts.Add(AssistantService.WordBreak().Replace(value, " "));
                    break;
            }
        }

        var path = link.Screen switch
        {
            AdminLinks.Dashboard => "/dashboard",
            AdminLinks.Trends => "/dashboard/trends",
            AdminLinks.Requests => "/admin/requests",
            AdminLinks.Users => "/admin/users",
            AdminLinks.Catalogue => "/admin/sub-categories",
            AdminLinks.Audit => "/admin/audit",
            AdminLinks.SignIns => "/admin/sign-ins",
            AdminLinks.Routing => "/admin/routing",
            AdminLinks.Approvals => "/approvals",
            _ => null,
        };

        return path is null ? null : new AdminLinkDto(parts.Count == 0 ? title : $"{title}: {string.Join(", ", parts)}", path, query);
    }
}
