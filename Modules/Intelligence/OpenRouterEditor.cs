using System.Net.Http.Headers;
using System.Text.Json;
using DigestTool.Core;
using DigestTool.Core.Networking;

namespace DigestTool.Intelligence;

public sealed class OpenRouterEditor(
    ProviderHttp http,
    OpenRouterRequest template,
    EditorSettings settings,
    string instructions,
    string? apiKey,
    TimeProvider clock) : IDigestEditor
{
    public string Model => template.Model;
    public string RequestName => settings.Request;
    public int BatchSize => settings.BatchSize;
    public bool HasKey => !string.IsNullOrWhiteSpace(apiKey);

    public async Task<int?> CheckAccessAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://openrouter.ai/api/v1/key");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        using var response = await http.ReadJsonAsync(request, cancellationToken, OpenRouterFailure.ReadAsync);
        var data = response.RootElement.Field("data");
        if (data.ValueKind != JsonValueKind.Object)
        {
            throw IntegrationException.Invalid("Missing OpenRouter key details");
        }

        return Count(data.Field("free_model_daily_requests"), "remaining");
    }

    public async Task<EditorialResult> SummarizeAsync(EditorialInput input, CancellationToken cancellationToken)
    {
        var prompt = new EvidencePrompt(input);
        using var request = template.Create(apiKey, instructions, prompt.Body);
        using var response = await http.ReadJsonAsync(request, cancellationToken, OpenRouterFailure.ReadAsync);
        var root = response.RootElement;
        var content = ReadContent(root);
        var output = Decode(content);
        var usage = root.Field("usage");
        var model = root.String("model");
        if (model.Length is 0 or > 160 || !model.All(c => char.IsAsciiLetterOrDigit(c) || "-._:/".Contains(c)))
        {
            model = Model;
        }

        return new(prompt.Resolve(output), model, Count(usage, "prompt_tokens"), Count(usage, "completion_tokens"));
    }

    private string ReadContent(JsonElement root)
    {
        var choice = root.Field("choices").List().FirstOrDefault();
        OpenRouterFailure.Check(root.Field("error"), clock.GetUtcNow());
        OpenRouterFailure.Check(choice.Field("error"), clock.GetUtcNow());
        var message = choice.Field("message");
        if (message.String("refusal").Length > 0)
        {
            throw IntegrationException.Invalid("Model refused the request");
        }

        return choice.String("finish_reason") switch
        {
            "length" => throw IntegrationException.Invalid("Output token limit reached"),
            "content_filter" => throw IntegrationException.Invalid("Blocked by content filter"),
            "error" => throw IntegrationException.Invalid("Generation failed"),
            _ when string.IsNullOrWhiteSpace(message.String("content")) =>
                throw IntegrationException.Invalid("No summary text returned"),
            _ => message.String("content")
        };
    }

    private static EditorialOutput Decode(string content)
    {
        try
        {
            return JsonSerializer.Deserialize<EditorialOutput>(content, DigestJson.Options)
                ?? throw IntegrationException.Invalid("Empty digest");
        }
        catch (JsonException)
        {
            throw IntegrationException.Invalid("Invalid digest JSON or schema");
        }
    }

    private static int? Count(JsonElement usage, string field)
    {
        var value = usage.Field(field);
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var count) ? count : null;
    }
}
