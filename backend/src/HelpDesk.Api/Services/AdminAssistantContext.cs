using System.Globalization;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Infrastructure.Ai;
using HelpDesk.Api.Services.Workflow;

namespace HelpDesk.Api.Services;

/// <summary>What a card under an answer, and a reference in it, need to know about a request the model was given.</summary>
public sealed record AdminSeen(int Id, string Reference, string Title, string Status, Priority Priority, SlaState Sla, string DueText);

/// <summary>
/// The tokens of one question to the Admin's assistant. Every request and every person the model is shown gets a token (<c>[REQ_3]</c>,
/// <c>[NAME_2]</c>), the same one each time within the question, and free text goes through the redaction session. The code turns the
/// tokens back into references and names afterwards, and a token it did not hand out is never turned into anything. One context belongs to
/// one question and is never shared.
/// </summary>
public sealed class AdminAssistantContext
{
    private readonly Dictionary<string, AdminSeen> requestsByToken = new(StringComparer.Ordinal);
    private readonly Dictionary<int, string> tokenOfRequest = [];
    private readonly Dictionary<string, int> peopleByToken = new(StringComparer.Ordinal);
    private readonly Dictionary<int, string> tokenOfPerson = [];
    private readonly Dictionary<string, int> subCategories;

    public AdminAssistantContext(IEnumerable<string> knownNames, IEnumerable<(int Id, string Name)> subCategoryNames, TimeSpan offset)
    {
        Session = new AiRedactionSession(knownNames);
        subCategories = subCategoryNames.GroupBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(group => group.Key, group => group.First().Id, StringComparer.OrdinalIgnoreCase);
        Offset = offset;
    }

    public AiRedactionSession Session { get; }

    public TimeSpan Offset { get; }

    public IReadOnlyDictionary<string, AdminSeen> Requests => requestsByToken;

    public IReadOnlyDictionary<string, int> People => peopleByToken;

    public IEnumerable<string> SubCategoryNames => subCategories.Keys;

    public int? SubCategoryId(string name) => subCategories.TryGetValue(name.Trim(), out var id) ? id : null;

    /// <summary>The placeholder of a person. Two people with the same name are told apart by their number, which shows in the answer too.</summary>
    public string Person(int id, string fullName)
    {
        if (tokenOfPerson.TryGetValue(id, out var known))
        {
            return known;
        }

        var token = Session.PlaceholderFor("NAME", fullName);
        if (peopleByToken.TryGetValue(token, out var owner) && owner != id)
        {
            token = Session.PlaceholderFor("NAME", $"{fullName} (user {id.ToString(CultureInfo.InvariantCulture)})");
        }

        peopleByToken[token] = id;
        tokenOfPerson[id] = token;
        return token;
    }

    /// <summary>The token of a request. The first time it also remembers what a card needs.</summary>
    public string Request(Request request, SlaSnapshot sla, string dueText)
    {
        if (tokenOfRequest.TryGetValue(request.Id, out var known))
        {
            return known;
        }

        var token = $"[REQ_{(tokenOfRequest.Count + 1).ToString(CultureInfo.InvariantCulture)}]";
        tokenOfRequest[request.Id] = token;
        requestsByToken[token] = new AdminSeen(
            request.Id,
            AssistantService.ReferenceOf(request),
            request.Title,
            StatusTransitions.Label(request.Status, request.HoldReason),
            request.Priority,
            sla.State,
            dueText);
        return token;
    }

    public bool TryRequestId(string token, out int id)
    {
        if (requestsByToken.TryGetValue(token, out var seen))
        {
            id = seen.Id;
            return true;
        }

        id = 0;
        return false;
    }

    public bool TryPersonId(string token, out int id) => peopleByToken.TryGetValue(token, out id);

    /// <summary>The real references and names back in place of the tokens. A token that was not handed out becomes "another request".</summary>
    public string Finish(string text) =>
        AssistantService.Finish(text, requestsByToken.ToDictionary(pair => pair.Key, pair => ToSeen(pair.Value), StringComparer.Ordinal), Session);

    private static AssistantService.Seen ToSeen(AdminSeen seen) => new(seen.Id, seen.Reference, seen.Title, seen.Status, seen.Priority, seen.Sla, seen.DueText);
}
