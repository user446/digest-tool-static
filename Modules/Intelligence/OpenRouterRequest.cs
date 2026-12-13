using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using DigestTool.Core.Networking;

namespace DigestTool.Intelligence;

public sealed class OpenRouterRequest
{
    private const string Endpoint = "https://openrouter.ai/api/v1/chat/completions";
    private static readonly JsonElement Placeholders =
        JsonSerializer.SerializeToElement(Messages("{{instructions}}", "{{evidence}}"));

    private readonly JsonElement _body;
    public string Model => _body.String("model");

    private OpenRouterRequest(JsonElement body)
    {
        _body = body;
    }

    public static OpenRouterRequest Parse(string command)
    {
        var json = new CurlCommand(Endpoint).ReadBody(command);
        try
        {
            var body = JsonElement.Parse(json, new JsonDocumentOptions { AllowDuplicateProperties = false });
            Validate(body);
            return new(body);
        }
        catch (JsonException error)
        {
            throw new InvalidDataException($"Invalid curl JSON near body line {error.LineNumber + 1}. Use one inline object with unique fields.");
        }
    }

    internal HttpRequestMessage Create(string? key, string instructions, string evidence)
    {
        var body = _body.EnumerateObject().ToDictionary(field => field.Name, field => (object)field.Value);
        body["messages"] = Messages(instructions, evidence);
        body["stream"] = false;
        body["response_format"] = new
        {
            type = "json_schema",
            json_schema = new { name = "digest", strict = true, schema = DigestSchema.Strict }
        };
        body["provider"] = new { data_collection = "deny", allow_fallbacks = true };

        var request = new HttpRequestMessage(HttpMethod.Post, Endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        request.Content = JsonContent.Create(body);
        return request;
    }

    private static object Messages(string instructions, string evidence)
    {
        return new[]
        {
            new { role = "system", content = instructions },
            new { role = "user", content = evidence }
        };
    }

    private static void Validate(JsonElement body)
    {
        var model = body.String("model");
        if (model.Length is <= 5 or > 160 || !model.EndsWith(":free", StringComparison.Ordinal) ||
            !model[..^5].All(character => char.IsAsciiLetterOrDigit(character) || "-_./".Contains(character)))
        {
            throw new InvalidDataException("Use a single OpenRouter model ID ending in :free.");
        }

        var messages = body.Field("messages");
        if (messages.ValueKind != JsonValueKind.Array || !JsonElement.DeepEquals(messages, Placeholders))
        {
            throw new InvalidDataException("Use {{instructions}} as the system message and {{evidence}} as the user message.");
        }

        var tokens = body.Field("max_tokens");
        if (tokens.ValueKind != JsonValueKind.Number || !tokens.TryGetInt32(out var limit) || limit < 1)
        {
            throw new InvalidDataException("Set max_tokens to a positive integer.");
        }

        if (!body.EnumerateObject().All(Supported))
        {
            throw new InvalidDataException("Unsupported request field or value. Check sampling options and leave streaming off.");
        }
    }

    private static bool Supported(JsonProperty field)
    {
        return field.Name switch
        {
            "model" or "messages" or "max_tokens" => true,
            "stream" => field.Value.ValueKind == JsonValueKind.False,
            "reasoning" => field.Value.ValueKind == JsonValueKind.Object,
            "temperature" or "top_p" or "top_k" or "min_p" or "seed" or "frequency_penalty" or
                "presence_penalty" or "repetition_penalty" => field.Value.ValueKind == JsonValueKind.Number,
            _ => false
        };
    }
}
