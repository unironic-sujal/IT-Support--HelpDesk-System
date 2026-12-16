using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;

namespace HelpDesk.Api.Infrastructure.Ai;

/// <summary>
/// Adapter for the Gemini API (Google AI Studio). It plugs in behind <see cref="IAiProvider"/>, so no business logic knows it.
/// The instruction travels in the system instruction and the user's text in the content, and the answer is forced into a
/// JSON shape by a response schema (US-11.1 AC7). The key is sent in a header, never in the address, and is never logged.
/// Anything unexpected throws, and <see cref="AiService"/> then uses the rule-based fallback.
/// </summary>
public sealed class GeminiAiProvider(IHttpClientFactory httpClients, IOptions<AiOptions> options) : IAiProvider
{
    public const string Name = "Gemini";
    public const string HttpClientName = "gemini";
    public const string DefaultEndpoint = "https://generativelanguage.googleapis.com/v1beta/";
    public const string DefaultModel = "gemini-3.5-flash-lite";

    private const int MaxResponseBytes = 64 * 1024;
    private const int SummaryTokens = 300;
    private const int CheckTokens = 200;
    private const int IntakeTokens = 700;
    private const int ReasonTokens = 400;
    private const int UrgencyTokens = 100;
    private const int CatchUpTokens = 400;
    private const int ReplyTokens = 500;
    private const int DigestTokens = 900;
    private const int AssistantTokens = 900;
    private const int AdminAssistantTokens = 1600;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(300);

    public async Task<string> SummarizeAsync(AiRequest request, int maxLines, CancellationToken cancellationToken)
    {
        var prompt = AiPrompt.Summary(request, maxLines);
        var schema = new JsonObject
        {
            ["type"] = "OBJECT",
            ["properties"] = new JsonObject
            {
                ["lines"] = new JsonObject
                {
                    ["type"] = "ARRAY",
                    ["items"] = new JsonObject { ["type"] = "STRING" },
                    ["minItems"] = 1,
                    ["maxItems"] = maxLines,
                },
            },
            ["required"] = new JsonArray("lines"),
        };

        using var answer = await AskAsync(prompt, schema, SummaryTokens, cancellationToken);
        if (!answer.RootElement.TryGetProperty("lines", out var lines) || lines.ValueKind != JsonValueKind.Array)
        {
            throw new AiProviderException("The answer has no lines.");
        }

        var text = lines.EnumerateArray()
            .Where(line => line.ValueKind == JsonValueKind.String)
            .Select(line => AiText.Clean(line.GetString()))
            .Where(line => line.Length > 0)
            .Select(line => line.Replace('\n', ' '));

        return string.Join('\n', text);
    }

    public async Task<ReasonCheck> CheckReasonAsync(AiRequest request, CancellationToken cancellationToken)
    {
        var prompt = AiPrompt.ReasonCheck(request);
        var schema = new JsonObject
        {
            ["type"] = "OBJECT",
            ["properties"] = new JsonObject
            {
                ["isClear"] = new JsonObject { ["type"] = "BOOLEAN" },
                ["tip"] = new JsonObject { ["type"] = "STRING" },
            },
            ["required"] = new JsonArray("isClear", "tip"),
        };

        using var answer = await AskAsync(prompt, schema, CheckTokens, cancellationToken);
        var root = answer.RootElement;
        if (!root.TryGetProperty("isClear", out var isClear) || isClear.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
            || !root.TryGetProperty("tip", out var tip) || tip.ValueKind != JsonValueKind.String)
        {
            throw new AiProviderException("The answer is not a clear or not-clear verdict with a tip.");
        }

        return new ReasonCheck(isClear.GetBoolean(), AiText.Clean(tip.GetString()).Replace('\n', ' '));
    }

    public async Task<IntakeTurn> IntakeTurnAsync(IntakeRequest request, CancellationToken cancellationToken)
    {
        var prompt = AiPrompt.Intake(request);
        static JsonObject Field(string type) => new() { ["type"] = type, ["nullable"] = true };

        var schema = new JsonObject
        {
            ["type"] = "OBJECT",
            ["properties"] = new JsonObject
            {
                ["reply"] = new JsonObject { ["type"] = "STRING" },
                ["subCategoryId"] = Field("INTEGER"),
                ["title"] = Field("STRING"),
                ["description"] = Field("STRING"),
                ["assetTag"] = Field("STRING"),
                ["deviceType"] = Field("STRING"),
                ["targetSystem"] = Field("STRING"),
                ["vpnStartDate"] = Field("STRING"),
                ["vpnMonths"] = Field("INTEGER"),
                ["vpnReason"] = Field("STRING"),
            },
            ["required"] = new JsonArray("reply", "subCategoryId", "title", "description", "assetTag", "deviceType", "targetSystem", "vpnStartDate", "vpnMonths", "vpnReason"),
        };

        using var answer = await AskAsync(prompt, schema, IntakeTokens, cancellationToken);
        var root = answer.RootElement;
        var reply = Text(root, "reply");
        if (string.IsNullOrWhiteSpace(reply))
        {
            throw new AiProviderException("The answer has no reply.");
        }

        return new IntakeTurn(
            reply.Replace('\n', ' '),
            Number(root, "subCategoryId"),
            Text(root, "title"),
            Text(root, "description"),
            Text(root, "assetTag"),
            Text(root, "deviceType"),
            Text(root, "targetSystem"),
            Text(root, "vpnStartDate"),
            Number(root, "vpnMonths"),
            Text(root, "vpnReason"));
    }

    public async Task<IReadOnlyList<string>> ExplainAssigneeChoiceAsync(AssigneeExplainRequest request, CancellationToken cancellationToken)
    {
        var prompt = AiPrompt.AssigneeChoice(request);
        var schema = new JsonObject
        {
            ["type"] = "OBJECT",
            ["properties"] = new JsonObject
            {
                ["reasons"] = new JsonObject
                {
                    ["type"] = "ARRAY",
                    ["items"] = new JsonObject { ["type"] = "STRING" },
                    ["minItems"] = request.Candidates.Count,
                    ["maxItems"] = request.Candidates.Count,
                },
            },
            ["required"] = new JsonArray("reasons"),
        };

        using var answer = await AskAsync(prompt, schema, ReasonTokens, cancellationToken);
        if (!answer.RootElement.TryGetProperty("reasons", out var reasons) || reasons.ValueKind != JsonValueKind.Array)
        {
            throw new AiProviderException("The answer has no reasons.");
        }

        return reasons.EnumerateArray()
            .Select(reason => reason.ValueKind == JsonValueKind.String
                ? AiText.Clean(reason.GetString()).Replace('\n', ' ')
                : throw new AiProviderException("A reason is not text."))
            .ToList();
    }

    public async Task<UrgencyCues> ReadUrgencyAsync(UrgencyRequest request, CancellationToken cancellationToken)
    {
        var prompt = AiPrompt.Urgency(request);
        static JsonObject FlagSchema() => new() { ["type"] = "BOOLEAN" };

        var schema = new JsonObject
        {
            ["type"] = "OBJECT",
            ["properties"] = new JsonObject
            {
                ["blocksWork"] = FlagSchema(),
                ["affectsMany"] = FlagSchema(),
                ["hasDeadline"] = FlagSchema(),
                ["hasWorkaround"] = FlagSchema(),
            },
            ["required"] = new JsonArray("blocksWork", "affectsMany", "hasDeadline", "hasWorkaround"),
        };

        using var answer = await AskAsync(prompt, schema, UrgencyTokens, cancellationToken);
        var root = answer.RootElement;

        bool Flag(string name) =>
            root.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? value.GetBoolean()
                : throw new AiProviderException($"The property {name} is not true or false.");

        return new UrgencyCues(Flag("blocksWork"), Flag("affectsMany"), Flag("hasDeadline"), Flag("hasWorkaround"));
    }

    public async Task<IReadOnlyList<string>> CatchUpAsync(ThreadRequest request, CancellationToken cancellationToken)
    {
        var prompt = AiPrompt.CatchUp(request);
        var schema = new JsonObject
        {
            ["type"] = "OBJECT",
            ["properties"] = new JsonObject
            {
                ["lines"] = new JsonObject
                {
                    ["type"] = "ARRAY",
                    ["items"] = new JsonObject { ["type"] = "STRING" },
                    ["minItems"] = 1,
                    ["maxItems"] = 3,
                },
            },
            ["required"] = new JsonArray("lines"),
        };

        using var answer = await AskAsync(prompt, schema, CatchUpTokens, cancellationToken);
        if (!answer.RootElement.TryGetProperty("lines", out var lines) || lines.ValueKind != JsonValueKind.Array)
        {
            throw new AiProviderException("The answer has no lines.");
        }

        return lines.EnumerateArray()
            .Select(line => line.ValueKind == JsonValueKind.String
                ? AiText.Clean(line.GetString()).Replace('\n', ' ')
                : throw new AiProviderException("A line is not text."))
            .Where(line => line.Length > 0)
            .ToList();
    }

    public async Task<string> DraftReplyAsync(ReplyDraftRequest request, CancellationToken cancellationToken)
    {
        var prompt = AiPrompt.ReplyDraft(request);
        var schema = new JsonObject
        {
            ["type"] = "OBJECT",
            ["properties"] = new JsonObject { ["reply"] = new JsonObject { ["type"] = "STRING" } },
            ["required"] = new JsonArray("reply"),
        };

        using var answer = await AskAsync(prompt, schema, ReplyTokens, cancellationToken);
        var reply = Text(answer.RootElement, "reply");
        return string.IsNullOrWhiteSpace(reply) ? throw new AiProviderException("The answer has no reply.") : reply;
    }

    public async Task<DigestAnswer> DigestAsync(DigestRequest request, CancellationToken cancellationToken)
    {
        var prompt = AiPrompt.Digest(request);
        JsonObject Lines(int most) => new()
        {
            ["type"] = "ARRAY",
            ["items"] = new JsonObject { ["type"] = "STRING" },
            ["maxItems"] = most,
        };

        var schema = new JsonObject
        {
            ["type"] = "OBJECT",
            ["properties"] = new JsonObject
            {
                ["headline"] = new JsonObject { ["type"] = "STRING" },
                ["highlights"] = Lines(DigestChecks.MaxHighlights),
                ["watch"] = Lines(DigestChecks.MaxWatch),
                ["themes"] = Lines(DigestChecks.MaxThemes),
            },
            ["required"] = new JsonArray("headline", "highlights", "watch", "themes"),
        };

        using var answer = await AskAsync(prompt, schema, DigestTokens, cancellationToken);
        var headline = Text(answer.RootElement, "headline") ?? throw new AiProviderException("The answer has no headline.");
        return new DigestAnswer(
            headline.Replace('\n', ' '),
            Strings(answer.RootElement, "highlights"),
            Strings(answer.RootElement, "watch"),
            Strings(answer.RootElement, "themes"));
    }

    public Task<AssistantTurn> AssistAsync(AssistantRequest request, CancellationToken cancellationToken) =>
        TurnAsync(AiPrompt.Assistant(request), false, cancellationToken);

    public Task<AssistantTurn> AssistRequesterAsync(RequesterAssistRequest request, CancellationToken cancellationToken) =>
        TurnAsync(AiPrompt.RequesterAssistant(request), true, cancellationToken);

    /// <summary>One turn of either assistant: the same fixed shape, whoever is asking. Only a Requester can be sent to the page for a new request.</summary>
    private async Task<AssistantTurn> TurnAsync(AiPromptParts prompt, bool canSuggestNewRequest, CancellationToken cancellationToken)
    {
        JsonObject Tokens(int most) => new()
        {
            ["type"] = "ARRAY",
            ["items"] = new JsonObject { ["type"] = "STRING" },
            ["maxItems"] = most,
        };

        var schema = new JsonObject
        {
            ["type"] = "OBJECT",
            ["properties"] = new JsonObject
            {
                ["onTopic"] = new JsonObject { ["type"] = "BOOLEAN" },
                ["answer"] = new JsonObject { ["type"] = "STRING", ["nullable"] = true },
                ["references"] = Tokens(AssistantChecks.MaxReferences),
                ["needThreads"] = Tokens(AssistantChecks.MaxThreads),
                ["needResolvedDays"] = new JsonObject { ["type"] = "INTEGER", ["nullable"] = true },
            },
            ["required"] = new JsonArray("onTopic", "answer", "references", "needThreads", "needResolvedDays"),
        };

        if (canSuggestNewRequest)
        {
            schema["properties"]!["suggestNewRequest"] = new JsonObject { ["type"] = "BOOLEAN" };
            schema["required"]!.AsArray().Add("suggestNewRequest");
        }

        using var answer = await AskAsync(prompt, schema, AssistantTokens, cancellationToken);
        var root = answer.RootElement;
        if (!root.TryGetProperty("onTopic", out var onTopic) || onTopic.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            throw new AiProviderException("The answer does not say whether it is about the help desk.");
        }

        return new AssistantTurn(
            onTopic.GetBoolean(),
            Text(root, "answer"),
            Strings(root, "references").Select(AssistantChecks.NormaliseHandle).ToList(),
            Strings(root, "needThreads").Select(AssistantChecks.NormaliseHandle).ToList(),
            Number(root, "needResolvedDays"),
            canSuggestNewRequest && root.TryGetProperty("suggestNewRequest", out var suggest) && suggest.ValueKind == JsonValueKind.True);
    }

    public async Task<AdminTurn> AssistAdminAsync(AdminAssistRequest request, CancellationToken cancellationToken)
    {
        static JsonObject Pairs() => new()
        {
            ["type"] = "ARRAY",
            ["items"] = new JsonObject
            {
                ["type"] = "OBJECT",
                ["properties"] = new JsonObject
                {
                    ["name"] = new JsonObject { ["type"] = "STRING" },
                    ["value"] = new JsonObject { ["type"] = "STRING" },
                },
                ["required"] = new JsonArray("name", "value"),
            },
        };

        var schema = new JsonObject
        {
            ["type"] = "OBJECT",
            ["properties"] = new JsonObject
            {
                ["onTopic"] = new JsonObject { ["type"] = "BOOLEAN" },
                ["answer"] = new JsonObject { ["type"] = "STRING", ["nullable"] = true },
                ["references"] = new JsonObject
                {
                    ["type"] = "ARRAY",
                    ["items"] = new JsonObject { ["type"] = "STRING" },
                    ["maxItems"] = AdminChecks.MaxReferences,
                },
                ["links"] = new JsonObject
                {
                    ["type"] = "ARRAY",
                    ["maxItems"] = AdminLinks.MaxLinks,
                    ["items"] = new JsonObject
                    {
                        ["type"] = "OBJECT",
                        ["properties"] = new JsonObject
                        {
                            ["screen"] = new JsonObject { ["type"] = "STRING", ["enum"] = new JsonArray(AdminLinks.Screens.Select(screen => (JsonNode)JsonValue.Create(screen)!).ToArray()) },
                            ["request"] = new JsonObject { ["type"] = "STRING", ["nullable"] = true },
                            ["filters"] = Pairs(),
                        },
                        ["required"] = new JsonArray("screen", "request", "filters"),
                    },
                },
                ["tools"] = new JsonObject
                {
                    ["type"] = "ARRAY",
                    ["maxItems"] = AdminTools.MaxLooksPerRound,
                    ["items"] = new JsonObject
                    {
                        ["type"] = "OBJECT",
                        ["properties"] = new JsonObject
                        {
                            ["name"] = new JsonObject { ["type"] = "STRING", ["enum"] = new JsonArray(AdminTools.Names.Select(name => (JsonNode)JsonValue.Create(name)!).ToArray()) },
                            ["args"] = Pairs(),
                        },
                        ["required"] = new JsonArray("name", "args"),
                    },
                },
            },
            ["required"] = new JsonArray("onTopic", "answer", "references", "links", "tools"),
        };

        using var answer = await AskAsync(AiPrompt.AdminAssistant(request), schema, AdminAssistantTokens, cancellationToken);
        var root = answer.RootElement;
        if (!root.TryGetProperty("onTopic", out var onTopic) || onTopic.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            throw new AiProviderException("The answer does not say whether it is about the help desk.");
        }

        var links = new List<AdminLink>();
        foreach (var item in Objects(root, "links"))
        {
            var requestToken = Text(item, "request");
            links.Add(new AdminLink(
                Text(item, "screen") ?? string.Empty,
                requestToken is null ? null : AdminTokens.Normalise(requestToken),
                PairsOf(item, "filters")));
        }

        var tools = Objects(root, "tools")
            .Select(item => new AdminToolCall(Text(item, "name") ?? string.Empty, PairsOf(item, "args")))
            .ToList();

        return new AdminTurn(
            onTopic.GetBoolean(),
            Text(root, "answer"),
            Strings(root, "references").Select(AssistantChecks.NormaliseHandle).ToList(),
            links,
            tools);
    }

    /// <summary>The objects of an array property. A missing one is empty; one of another kind makes the answer unusable.</summary>
    private static List<JsonElement> Objects(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return [];
        }

        if (value.ValueKind != JsonValueKind.Array)
        {
            throw new AiProviderException($"The property {name} is not a list.");
        }

        return value.EnumerateArray()
            .Select(item => item.ValueKind == JsonValueKind.Object ? item : throw new AiProviderException($"An item of {name} is not an object."))
            .ToList();
    }

    /// <summary>A list of name and value pairs as a dictionary, with the values cleaned and tokens put in their one form. Empty values are left out.</summary>
    private static Dictionary<string, string> PairsOf(JsonElement root, string name)
    {
        var pairs = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in Objects(root, name))
        {
            var key = Text(item, "name");
            var value = Text(item, "value");
            if (key is not null && value is not null)
            {
                pairs[key] = AdminTokens.Normalise(value.Replace('\n', ' '));
            }
        }

        return pairs;
    }

    /// <summary>An array of strings, cleaned, without the empty ones. A missing one is empty; one of another kind makes the answer unusable.</summary>
    private static List<string> Strings(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return [];
        }

        if (value.ValueKind != JsonValueKind.Array)
        {
            throw new AiProviderException($"The property {name} is not a list.");
        }

        return value.EnumerateArray()
            .Select(item => item.ValueKind == JsonValueKind.String
                ? AiText.Clean(item.GetString()).Replace('\n', ' ')
                : throw new AiProviderException($"An item of {name} is not text."))
            .Where(item => item.Length > 0)
            .ToList();
    }

    /// <summary>A string property, cleaned. A missing, null or empty one is null; one of another kind makes the answer unusable.</summary>
    private static string? Text(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            throw new AiProviderException($"The property {name} is not text.");
        }

        var cleaned = AiText.Clean(value.GetString(), 4000);
        return cleaned.Length == 0 ? null : cleaned;
    }

    private static int? Number(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            ? number
            : throw new AiProviderException($"The property {name} is not a whole number.");
    }

    private async Task<JsonDocument> AskAsync(AiPromptParts prompt, JsonObject schema, int maxOutputTokens, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (string.IsNullOrWhiteSpace(settings.ApiKey))
        {
            throw new AiProviderException("No API key is set for the Gemini provider.");
        }

        var model = string.IsNullOrWhiteSpace(settings.Model) ? DefaultModel : settings.Model.Trim();
        var body = new JsonObject
        {
            ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = prompt.Instruction }) },
            ["contents"] = new JsonArray(new JsonObject
            {
                ["role"] = "user",
                ["parts"] = new JsonArray(new JsonObject { ["text"] = prompt.Data }),
            }),
            ["generationConfig"] = new JsonObject
            {
                ["temperature"] = 0,
                ["maxOutputTokens"] = maxOutputTokens,
                ["responseMimeType"] = "application/json",
                ["responseSchema"] = schema,
            },
        };

        // A request message can only be sent once, so each attempt builds its own.
        HttpRequestMessage BuildMessage()
        {
            var message = new HttpRequestMessage(HttpMethod.Post, $"models/{Uri.EscapeDataString(model)}:generateContent")
            {
                Content = JsonContent.Create(body),
            };
            message.Headers.Add("x-goog-api-key", settings.ApiKey);
            return message;
        }

        var client = httpClients.CreateClient(HttpClientName);
        using var first = BuildMessage();
        var response = await client.SendAsync(first, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

        // A 503 means the model is busy for a moment. One more try is cheap, and the caller's timeout still covers both.
        if (response.StatusCode == HttpStatusCode.ServiceUnavailable)
        {
            response.Dispose();
            await Task.Delay(RetryDelay, cancellationToken);
            using var second = BuildMessage();
            response = await client.SendAsync(second, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        }

        using var _ = response;
        if (!response.IsSuccessStatusCode)
        {
            throw new AiProviderException($"The Gemini API answered {(int)response.StatusCode}.");
        }

        await response.Content.LoadIntoBufferAsync(MaxResponseBytes, cancellationToken);
        using var envelope = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));

        var candidate = envelope.RootElement.TryGetProperty("candidates", out var candidates)
            && candidates.ValueKind == JsonValueKind.Array && candidates.GetArrayLength() > 0
                ? candidates[0]
                : throw new AiProviderException("The Gemini API gave no answer (it may have been blocked).");

        // Anything but a finished answer (cut off, blocked for safety) is not used.
        if (!candidate.TryGetProperty("finishReason", out var finish) || finish.GetString() != "STOP")
        {
            throw new AiProviderException("The Gemini answer did not finish normally.");
        }

        var text = candidate.TryGetProperty("content", out var content) && content.TryGetProperty("parts", out var parts) && parts.ValueKind == JsonValueKind.Array
            ? string.Concat(parts.EnumerateArray().Select(part => part.TryGetProperty("text", out var value) ? value.GetString() : null))
            : string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new AiProviderException("The Gemini answer is empty.");
        }

        try
        {
            return JsonDocument.Parse(text);
        }
        catch (JsonException)
        {
            throw new AiProviderException("The Gemini answer is not valid JSON.");
        }
    }
}

/// <summary>A provider answer that cannot be used. The message never holds the request text or the key.</summary>
public sealed class AiProviderException(string message) : Exception(message);
