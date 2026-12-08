using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using LifeDashboard.Core.Assistant;
using LifeDashboard.Core.Common;
using LifeDashboard.Infrastructure.Configuration;
using Microsoft.Extensions.Options;

namespace LifeDashboard.Infrastructure.Assistant;

/// <summary>
/// cortecs (OpenAI-kompatible API, https://docs.cortecs.ai). Jede Anfrage verlangt EU-Routing (<c>eu_native: true</c>):
/// nur Anbieter mit Sitz und Regulierung in der EU. Ausgeschaltet (Standard) oder ohne Schlüssel/Modell wird nichts gesendet.
/// </summary>
public sealed class CortecsAssistantClient(HttpClient http, IOptions<AssistantOptions> options) : IAssistantClient
{
    private static readonly Error Off = new("assistant.off", "Der Assistent ist ausgeschaltet (Assistant:Enabled, Schlüssel und Modell in der .env).");

    private AssistantOptions Options => options.Value;

    public bool IsAvailable => Options.IsConfigured;

    public async Task<Result<string>> CompleteAsync(IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        if (!IsAvailable)
        {
            return Result<string>.Failure(Off);
        }

        if (messages.Count == 0)
        {
            return Result<string>.Failure(new Error("assistant.empty", "Keine Frage."));
        }

        var body = new CompletionRequest(Options.Model!, [.. messages.Select(m => new Message(m.Role, m.Content))], Options.MaxOutputTokens, EuNative: true);
        using var request = new HttpRequestMessage(HttpMethod.Post, Url("chat/completions")) { Content = JsonContent.Create(body, options: Json) };
        var response = await SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.IsFailure)
        {
            return Result<string>.Failure(response.Error);
        }

        using var message = response.Value;
        try
        {
            var result = await message.Content.ReadFromJsonAsync<CompletionResponse>(Json, cancellationToken).ConfigureAwait(false);
            var text = result?.Choices?.FirstOrDefault()?.Message?.Content;
            return string.IsNullOrWhiteSpace(text)
                ? Result<string>.Failure(new Error("assistant.answer", "Leere Antwort vom Modell."))
                : Result<string>.Success(text.Trim());
        }
        catch (JsonException)
        {
            return Result<string>.Failure(new Error("assistant.answer", "Unerwartete Antwort von cortecs."));
        }
    }

    /// <summary><c>GET /models?eu_native=true</c>: liefert nur Modelle, die über EU-Anbieter erreichbar sind. Kostet keine Tokens.</summary>
    public async Task<Result<string>> CheckConnectionAsync(CancellationToken cancellationToken = default)
    {
        if (!IsAvailable)
        {
            return Result<string>.Failure(Off);
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, Url("models?eu_native=true"));
        var response = await SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.IsFailure)
        {
            return Result<string>.Failure(response.Error);
        }

        using var message = response.Value;
        try
        {
            var models = await message.Content.ReadFromJsonAsync<ModelList>(Json, cancellationToken).ConfigureAwait(false);
            var ids = models?.Data?.Select(m => m.Id).OfType<string>().ToList() ?? [];
            return ids.Contains(Options.Model!, StringComparer.Ordinal)
                ? Result<string>.Success($"Verbindung in Ordnung. Modell „{Options.Model}“ ist über EU-Anbieter verfügbar.")
                : Result<string>.Failure(new Error("assistant.model", $"Verbindung in Ordnung, aber das Modell „{Options.Model}“ ist mit EU-Routing nicht verfügbar ({ids.Count} EU-Modelle gefunden)."));
        }
        catch (JsonException)
        {
            return Result<string>.Failure(new Error("assistant.answer", "Unerwartete Antwort von cortecs."));
        }
    }

    private Uri Url(string path) => new(new Uri(Options.BaseUrl.TrimEnd('/') + "/"), path);

    private async Task<Result<HttpResponseMessage>> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Options.ApiKey);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            return Result<HttpResponseMessage>.Failure(new Error("assistant.network", "cortecs ist nicht erreichbar."));
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Result<HttpResponseMessage>.Failure(new Error("assistant.timeout", "Keine Antwort von cortecs (Zeitüberschreitung)."));
        }

        if (response.IsSuccessStatusCode)
        {
            return Result<HttpResponseMessage>.Success(response);
        }

        var status = response.StatusCode;
        response.Dispose();
        return Result<HttpResponseMessage>.Failure(status switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => new Error("assistant.key", "API-Schlüssel ungültig oder abgelaufen."),
            HttpStatusCode.TooManyRequests => new Error("assistant.limit", "Zu viele Anfragen, bitte später erneut versuchen."),
            _ => new Error("assistant.status", $"cortecs antwortet mit Fehler {(int)status}."),
        });
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record CompletionRequest(
        string Model,
        IReadOnlyList<Message> Messages,
        [property: JsonPropertyName("max_tokens")] int MaxTokens,
        [property: JsonPropertyName("eu_native")] bool EuNative);

    private sealed record Message(string Role, string Content);

    private sealed record CompletionResponse(IReadOnlyList<Choice>? Choices);

    private sealed record Choice(Message? Message);

    private sealed record ModelList(IReadOnlyList<ModelInfo>? Data);

    private sealed record ModelInfo(string? Id);
}
