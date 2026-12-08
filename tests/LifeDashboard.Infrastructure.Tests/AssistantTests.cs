using System.Net;
using System.Text.Json;
using LifeDashboard.Core.Assistant;
using LifeDashboard.Infrastructure.Assistant;
using LifeDashboard.Infrastructure.Configuration;
using Microsoft.Extensions.Options;

namespace LifeDashboard.Infrastructure.Tests;

public sealed class CortecsAssistantTests
{
    private const string Answer = """{"choices":[{"message":{"role":"assistant","content":"  Du hast morgen 3 Termine. "}}]}""";
    private const string Models = """{"data":[{"id":"mistral-small-2503"},{"id":"llama-3.3-70b"}]}""";

    private static AssistantOptions On(string model = "mistral-small-2503") => new() { Enabled = true, ApiKey = "test-key", Model = model };

    private static CortecsAssistantClient Client(RoutingHandler handler, AssistantOptions options)
        => new(new HttpClient(handler), Options.Create(options));

    [Fact]
    public async Task Sends_nothing_while_switched_off_or_incomplete()
    {
        var handler = new RoutingHandler().On("cortecs", HttpStatusCode.OK, Answer);
        AssistantOptions[] off =
        [
            new(),
            new() { ApiKey = "k", Model = "m" },
            new() { Enabled = true, Model = "m" },
            new() { Enabled = true, ApiKey = "k" },
            new() { Enabled = true, ApiKey = "k", Model = "m", BaseUrl = "http://api.cortecs.ai/v1" },
        ];

        foreach (var options in off)
        {
            var client = Client(handler, options);
            client.IsAvailable.Should().BeFalse();
            (await client.CompleteAsync([ChatMessage.User("Hallo")])).Error.Code.Should().Be("assistant.off");
            (await client.CheckConnectionAsync()).Error.Code.Should().Be("assistant.off");
        }

        handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task Chat_request_asks_for_eu_routing()
    {
        string? body = null;
        var handler = new RoutingHandler().On("api.cortecs.ai/v1/chat/completions", request =>
        {
            body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            request.Headers.Authorization!.ToString().Should().Be("Bearer test-key");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Answer) };
        });

        var answer = await Client(handler, On()).CompleteAsync([ChatMessage.System("Antworte kurz."), ChatMessage.User("Was steht morgen an?")]);

        answer.Value.Should().Be("Du hast morgen 3 Termine.");
        handler.Requests.Single().Method.Should().Be(HttpMethod.Post);
        using var json = JsonDocument.Parse(body!);
        json.RootElement.GetProperty("eu_native").GetBoolean().Should().BeTrue();
        json.RootElement.GetProperty("model").GetString().Should().Be("mistral-small-2503");
        json.RootElement.GetProperty("max_tokens").GetInt32().Should().Be(800);
        json.RootElement.GetProperty("messages")[1].GetProperty("role").GetString().Should().Be("user");
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "assistant.key")]
    [InlineData(HttpStatusCode.TooManyRequests, "assistant.limit")]
    [InlineData(HttpStatusCode.BadGateway, "assistant.status")]
    public async Task Errors_are_reported_without_details(HttpStatusCode status, string code)
    {
        var handler = new RoutingHandler().On("chat/completions", status, """{"error":"secret details"}""");

        var answer = await Client(handler, On()).CompleteAsync([ChatMessage.User("Hallo")]);

        answer.Error.Code.Should().Be(code);
        answer.Error.Message.Should().NotContain("secret");
    }

    [Fact]
    public async Task Connection_check_lists_only_eu_models()
    {
        var handler = new RoutingHandler().On("/models?eu_native=true", HttpStatusCode.OK, Models);

        (await Client(handler, On()).CheckConnectionAsync()).IsSuccess.Should().BeTrue();
        (await Client(handler, On("gpt-4o")).CheckConnectionAsync()).Error.Code.Should().Be("assistant.model");
        handler.Requests.Should().OnlyContain(r => r.Method == HttpMethod.Get && r.RequestUri!.Host == "api.cortecs.ai");
    }
}
