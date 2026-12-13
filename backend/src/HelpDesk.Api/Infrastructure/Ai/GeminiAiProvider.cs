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
