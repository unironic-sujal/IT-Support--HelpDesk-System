using System.Net;
using System.Text;
using System.Text.Json;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Infrastructure.Ai;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;
using static HelpDesk.UnitTests.Infrastructure.AssistantSample;

namespace HelpDesk.UnitTests.Infrastructure;

public class AssistantProviderTests
{
    private const string Key = "test-key-123";

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public string? Body { get; private set; }

        public int Calls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return respond(request);
        }
    }

    private sealed class StubFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false) { BaseAddress = new Uri(GeminiAiProvider.DefaultEndpoint) };
    }

    private static HttpResponseMessage Answer(string json) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(new { candidates = new[] { new { content = new { parts = new[] { new { text = json } } }, finishReason = "STOP" } } }),
                Encoding.UTF8,
                "application/json"),
        };

    private static (AiService Service, StubHandler Handler) Create(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var handler = new StubHandler(respond);
        var options = Options.Create(new AiOptions { Provider = GeminiAiProvider.Name, ApiKey = Key });
        var services = new ServiceCollection();
        services.AddKeyedSingleton<IAiProvider>(GeminiAiProvider.Name, new GeminiAiProvider(new StubFactory(handler), options));
        return (new AiService(new RuleBasedAiProvider(), services.BuildServiceProvider(), options, NullLogger<AiService>.Instance), handler);
    }

    private static AssistantRequest Queue(string question = "What needs my first attention?") =>
        Ask(question, Workspace([Ticket("[REQ_1]", "Mail is down", Priority.High, sla: SlaState.Overdue, due: "overdue by 2h", reasons: ["Overdue by 2h"]), Ticket("[REQ_2]", "VPN is slow", rank: 2)]));

    [Fact]
    public async Task A_good_answer_is_read_and_used_and_the_request_carries_the_instruction_the_schema_and_the_facts()
    {
        var (service, handler) = Create(_ => Answer("""{"onTopic": true, "answer": "Start with [REQ_1] Mail is down.", "references": ["[REQ_1]"], "needThreads": [], "needResolvedDays": null}"""));

        var result = await service.AssistAsync(Queue());

        Assert.False(result.IsFallback);
        Assert.Equal(GeminiAiProvider.Name, result.Source);
        Assert.Equal("Start with [REQ_1] Mail is down.", result.Value.Answer);
        Assert.Equal(["[REQ_1]"], result.Value.References);

        using var body = JsonDocument.Parse(handler.Body!);
        var instruction = body.RootElement.GetProperty("systemInstruction").GetProperty("parts")[0].GetProperty("text").GetString();
        var data = body.RootElement.GetProperty("contents")[0].GetProperty("parts")[0].GetProperty("text").GetString();
        var properties = body.RootElement.GetProperty("generationConfig").GetProperty("responseSchema").GetProperty("properties");

        Assert.Contains("assistant of an Assignee", instruction);
        Assert.Contains("[REQ_1] rank 1 | High", data);
        Assert.Contains("onTopic", properties.EnumerateObject().Select(property => property.Name));
        Assert.Contains("needResolvedDays", properties.EnumerateObject().Select(property => property.Name));
        Assert.DoesNotContain(Key, handler.Body);
    }

    [Fact]
    public async Task References_written_without_their_brackets_are_read_as_the_same_tokens()
    {
        var (service, _) = Create(_ => Answer("""{"onTopic": true, "answer": "Start with [REQ_1] Mail is down.", "references": ["REQ_1", "req_2"], "needThreads": [], "needResolvedDays": null}"""));

        var result = await service.AssistAsync(Queue());

        Assert.False(result.IsFallback);
        Assert.Equal(["[REQ_1]", "[REQ_2]"], result.Value.References);
    }

    [Fact]
    public async Task An_answer_that_names_a_request_it_was_never_given_is_replaced_by_the_basic_answer()
    {
        var (service, _) = Create(_ => Answer("""{"onTopic": true, "answer": "Start with [REQ_9].", "references": ["[REQ_9]"], "needThreads": [], "needResolvedDays": null}"""));

        var result = await service.AssistAsync(Queue());

        Assert.True(result.IsFallback);
        Assert.Equal(RuleBasedAiProvider.Name, result.Source);
        Assert.Contains("[REQ_1] Mail is down", result.Value.Answer);
    }

    [Fact]
    public async Task An_off_topic_turn_is_accepted_so_the_help_desk_can_refuse_in_its_own_words()
    {
        var (service, _) = Create(_ => Answer("""{"onTopic": false, "answer": null, "references": [], "needThreads": [], "needResolvedDays": null}"""));

        var result = await service.AssistAsync(Queue("write me a fibonacci function in python"));

        Assert.False(result.IsFallback);
        Assert.False(result.Value.OnTopic);
    }

    [Fact]
    public async Task A_request_for_more_is_passed_on_in_the_first_round_and_refused_in_the_last()
    {
        const string wantsMore = """{"onTopic": true, "answer": null, "references": [], "needThreads": ["[REQ_2]"], "needResolvedDays": null}""";
        var (service, _) = Create(_ => Answer(wantsMore));

        var first = await service.AssistAsync(Queue());
        var last = await service.AssistAsync(Queue() with { IsLastRound = true });

        Assert.False(first.IsFallback);
        Assert.Equal(["[REQ_2]"], first.Value.NeedThreads);
        Assert.True(last.IsFallback);
        Assert.NotNull(last.Value.Answer);
    }

    [Theory]
    [InlineData("""{"answer": "Hello", "references": [], "needThreads": [], "needResolvedDays": null}""")]
    [InlineData("""{"onTopic": "yes", "answer": "Hello", "references": [], "needThreads": [], "needResolvedDays": null}""")]
    [InlineData("""{"onTopic": true, "answer": 5, "references": [], "needThreads": [], "needResolvedDays": null}""")]
    [InlineData("""{"onTopic": true, "answer": "Hello", "references": "none", "needThreads": [], "needResolvedDays": null}""")]
    [InlineData("""{"onTopic": true, "answer": "Hello", "references": [], "needThreads": [], "needResolvedDays": "many"}""")]
    [InlineData("""{"onTopic": true, "answer": "<script>alert(1)</script>", "references": [], "needThreads": [], "needResolvedDays": null}""")]
    public async Task An_answer_in_the_wrong_shape_or_with_markup_is_never_used(string json)
    {
        var (service, _) = Create(_ => Answer(json));

        var result = await service.AssistAsync(Queue());

        Assert.True(result.IsFallback);
    }

    [Fact]
    public async Task When_the_provider_fails_the_basic_answer_is_given()
    {
        var (service, handler) = Create(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));

        var result = await service.AssistAsync(Queue());

        Assert.True(handler.Calls >= 1);
        Assert.True(result.IsFallback);
        Assert.Equal(RuleBasedAiProvider.Name, result.Source);
    }

    [Fact]
    public async Task Only_the_last_twelve_messages_go_to_the_provider_and_each_is_cleaned()
    {
        var (service, handler) = Create(_ => Answer("""{"onTopic": true, "answer": "Fine.", "references": [], "needThreads": [], "needResolvedDays": null}"""));
        var messages = Enumerable.Range(1, 15).Select(index => new AssistantMessage(index % 2 == 1, $"message{index}​")).ToList();

        await service.AssistAsync(Queue() with { Messages = messages });

        using var body = JsonDocument.Parse(handler.Body!);
        var data = body.RootElement.GetProperty("contents")[0].GetProperty("parts")[0].GetProperty("text").GetString()!;
        Assert.DoesNotContain("message3", data.Replace("message13", string.Empty));
        Assert.Contains("message15", data);
        Assert.DoesNotContain('​', data);
    }
}
