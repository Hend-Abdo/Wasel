using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Wasel.Api.Assistant;

/// <summary>
/// Where the assistant's model comes from. Nothing here has a default that reaches a provider: with no
/// key the assistant uses the deterministic router instead.
///
/// Two wire formats are supported, both configured by the same three variables:
///   Provider "gemini" - Google's native generateContent API (functionDeclarations / functionCall /
///                       functionResponse, with the thought signature echoed back as Google requires).
///   Provider "openai" - any OpenAI-compatible chat-completions endpoint (OpenAI, Azure, OpenRouter,
///                       Groq, Together, Mistral, a local Ollama or vLLM). Gemini's own
///                       /v1beta/openai compatibility layer also speaks this, but it rejects a
///                       tool round trip that drops the thought signature, so the native path is the
///                       default for Google.
/// The provider is guessed from the base URL when it is not set explicitly.
/// </summary>
public sealed class LanguageModelOptions
{
    public string? Provider { get; set; }
    public string? BaseUrl { get; set; }
    public string? Model { get; set; }
    public string? ApiKey { get; set; }
    public double Temperature { get; set; } = 0.1;
    public int MaxToolRounds { get; set; } = 4;
    /// <summary>
    /// Gemini thinking budget: "low", "high" or empty to leave the model's default. Low keeps a
    /// tool-calling round to a few seconds instead of ten; the numbers come from the tools either way.
    /// </summary>
    public string? ThinkingLevel { get; set; } = "low";

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ApiKey) &&
        !string.IsNullOrWhiteSpace(Model) &&
        (IsGemini || !string.IsNullOrWhiteSpace(BaseUrl));

    public bool IsGemini =>
        string.Equals(Provider, "gemini", StringComparison.OrdinalIgnoreCase) ||
        (string.IsNullOrWhiteSpace(Provider) &&
         (BaseUrl ?? string.Empty).Contains("generativelanguage.googleapis.com", StringComparison.OrdinalIgnoreCase));

    public string ResolvedBaseUrl => (BaseUrl ?? (IsGemini
        ? "https://generativelanguage.googleapis.com/v1beta"
        : string.Empty)).TrimEnd('/');
}

/// <summary>One earlier turn of the conversation, so a follow-up question keeps its context.</summary>
public sealed record AssistantTurn(string Role, string Content);

public sealed record AssistantCompletion(string Text, IReadOnlyList<string> ToolsUsed, string Provider);

/// <summary>
/// A small tool-calling client. It sends the tool definitions the assistant exposes, runs whichever
/// tool the model asks for, sends the result back, and returns the model's final text. The model never
/// sees the database: it sees the JSON a tool returned, and it can only call the tools listed here.
/// </summary>
public sealed class LanguageModelClient
{
    private readonly HttpClient _http;
    private readonly LanguageModelOptions _options;
    private readonly Microsoft.Extensions.Logging.ILogger<LanguageModelClient>? _logger;

    public LanguageModelClient(HttpClient http, LanguageModelOptions options,
        Microsoft.Extensions.Logging.ILogger<LanguageModelClient>? logger = null)
    {
        _http = http;
        _options = options;
        _logger = logger;
    }

    public bool IsConfigured => _options.IsConfigured;

    public string Description => _options.IsConfigured
        ? $"{(_options.IsGemini ? "google gemini" : (_options.Provider ?? "openai-compatible"))} / {_options.Model}"
        : "none - deterministic router";

    public async Task<AssistantCompletion> CompleteAsync(string system, IReadOnlyList<AssistantTurn> history,
        string question, IReadOnlyList<AssistantTool> tools, Func<string, string, Task<string>> runTool,
        CancellationToken ct)
    {
        if (!_options.IsConfigured)
            throw new InvalidOperationException("No model is configured.");

        return _options.IsGemini
            ? await GeminiAsync(system, history, question, tools, runTool, ct)
            : await OpenAiCompatibleAsync(system, history, question, tools, runTool, ct);
    }

    // ----------------------------------------------------------------------------------------
    // Google Gemini, native generateContent with function calling.
    // ----------------------------------------------------------------------------------------
    private async Task<AssistantCompletion> GeminiAsync(string system, IReadOnlyList<AssistantTurn> history,
        string question, IReadOnlyList<AssistantTool> tools, Func<string, string, Task<string>> runTool,
        CancellationToken ct)
    {
        var contents = new JsonArray();
        foreach (var turn in history.TakeLast(12))
        {
            contents.Add(new JsonObject
            {
                ["role"] = turn.Role == "assistant" ? "model" : "user",
                ["parts"] = new JsonArray(new JsonObject { ["text"] = turn.Content })
            });
        }
        contents.Add(new JsonObject
        {
            ["role"] = "user",
            ["parts"] = new JsonArray(new JsonObject { ["text"] = question })
        });

        var declarations = new JsonArray();
        foreach (var tool in tools)
        {
            var properties = new JsonObject();
            foreach (var p in tool.Parameters)
                properties[p.Name] = new JsonObject { ["type"] = p.Type.ToUpperInvariant(), ["description"] = p.Description };
            declarations.Add(new JsonObject
            {
                ["name"] = tool.Name,
                ["description"] = tool.Description,
                ["parameters"] = new JsonObject { ["type"] = "OBJECT", ["properties"] = properties }
            });
        }

        var url = $"{_options.ResolvedBaseUrl}/models/{_options.Model}:generateContent";
        var used = new List<string>();

        for (var round = 0; round < Math.Max(1, _options.MaxToolRounds); round++)
        {
            var payload = new JsonObject
            {
                ["systemInstruction"] = new JsonObject
                {
                    ["parts"] = new JsonArray(new JsonObject { ["text"] = system })
                },
                ["contents"] = contents.DeepClone(),
                ["tools"] = new JsonArray(new JsonObject { ["functionDeclarations"] = declarations.DeepClone() }),
                ["generationConfig"] = GenerationConfig()
            };

            using var request = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json")
            };
            request.Headers.TryAddWithoutValidation("x-goog-api-key", _options.ApiKey);

            var started = System.Diagnostics.Stopwatch.StartNew();
            using var response = await _http.SendAsync(request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            _logger?.LogInformation("Gemini round {Round} took {Elapsed} ms (HTTP {Status}).",
                round + 1, started.ElapsedMilliseconds, (int)response.StatusCode);
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"Gemini returned {(int)response.StatusCode}: {Trim(body)}");

            var root = JsonNode.Parse(body) as JsonObject
                       ?? throw new InvalidOperationException("Gemini returned no JSON body.");

            if (root["promptFeedback"]?["blockReason"] is JsonNode blocked)
                throw new InvalidOperationException($"Gemini blocked the prompt: {blocked}");

            var candidate = root["candidates"]?.AsArray().FirstOrDefault() as JsonObject
                            ?? throw new InvalidOperationException("Gemini returned no candidate.");
            var parts = candidate["content"]?["parts"]?.AsArray();
            if (parts is null || parts.Count == 0)
                throw new InvalidOperationException($"Gemini returned no content ({candidate["finishReason"]}).");

            // Echo the model's own parts back verbatim: Gemini 3 attaches a thoughtSignature to a
            // function call and rejects the next request if it is dropped.
            var modelParts = new JsonArray();
            foreach (var part in parts) modelParts.Add(part?.DeepClone());

            var text = new StringBuilder();
            var calls = new List<(string Name, string Args)>();
            foreach (var part in parts)
            {
                if (part?["text"] is JsonNode t) text.Append(t.GetValue<string>());
                if (part?["functionCall"] is JsonObject call)
                    calls.Add((call["name"]?.GetValue<string>() ?? string.Empty,
                        call["args"]?.ToJsonString() ?? "{}"));
            }

            if (calls.Count == 0)
            {
                var answer = text.ToString().Trim();
                if (answer.Length == 0)
                    throw new InvalidOperationException($"Gemini returned no text ({candidate["finishReason"]}).");
                return new AssistantCompletion(answer, used, "gemini");
            }

            contents.Add(new JsonObject { ["role"] = "model", ["parts"] = modelParts });

            var responseParts = new JsonArray();
            foreach (var (name, args) in calls)
            {
                var result = await runTool(name, args);
                used.Add(name);
                responseParts.Add(new JsonObject
                {
                    ["functionResponse"] = new JsonObject
                    {
                        ["name"] = name,
                        ["response"] = new JsonObject { ["result"] = JsonNode.Parse(result) }
                    }
                });
            }
            contents.Add(new JsonObject { ["role"] = "user", ["parts"] = responseParts });
        }

        throw new InvalidOperationException("The model kept asking for tools without answering.");
    }

    // ----------------------------------------------------------------------------------------
    // OpenAI-compatible chat completions with tool_calls.
    // ----------------------------------------------------------------------------------------
    private async Task<AssistantCompletion> OpenAiCompatibleAsync(string system, IReadOnlyList<AssistantTurn> history,
        string question, IReadOnlyList<AssistantTool> tools, Func<string, string, Task<string>> runTool,
        CancellationToken ct)
    {
        // Dictionaries rather than anonymous types: the payload shape (role, content, tool_calls,
        // tool_call_id) stays explicit and serialises predictably whatever the provider echoes back.
        var messages = new List<Dictionary<string, object?>>
        {
            new() { ["role"] = "system", ["content"] = system }
        };
        foreach (var turn in history.TakeLast(12))
            messages.Add(new() { ["role"] = turn.Role == "assistant" ? "assistant" : "user", ["content"] = turn.Content });
        messages.Add(new() { ["role"] = "user", ["content"] = question });

        var used = new List<string>();

        for (var round = 0; round < Math.Max(1, _options.MaxToolRounds); round++)
        {
            var payload = new
            {
                model = _options.Model,
                temperature = _options.Temperature,
                messages,
                tools = tools.Select(t => new
                {
                    type = "function",
                    function = new
                    {
                        name = t.Name,
                        description = t.Description,
                        parameters = new
                        {
                            type = "object",
                            properties = t.Parameters.ToDictionary(p => p.Name, p => new { type = p.Type, description = p.Description }),
                            required = Array.Empty<string>()
                        }
                    }
                }).ToArray(),
                tool_choice = "auto"
            };

            using var request = new HttpRequestMessage(HttpMethod.Post, $"{_options.ResolvedBaseUrl}/chat/completions")
            {
                Content = JsonContent.Create(payload)
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);

            using var response = await _http.SendAsync(request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"Model endpoint returned {(int)response.StatusCode}: {Trim(body)}");

            using var document = JsonDocument.Parse(body);
            var message = document.RootElement.GetProperty("choices")[0].GetProperty("message");

            if (message.TryGetProperty("tool_calls", out var calls) && calls.ValueKind == JsonValueKind.Array && calls.GetArrayLength() > 0)
            {
                messages.Add(new Dictionary<string, object?>
                {
                    ["role"] = "assistant",
                    ["content"] = null,
                    // The raw call objects are echoed back untouched so provider extras
                    // (Gemini's thought signature rides along in extra_content) survive the round trip.
                    ["tool_calls"] = calls.Clone()
                });
                foreach (var call in calls.EnumerateArray())
                {
                    var name = call.GetProperty("function").GetProperty("name").GetString() ?? string.Empty;
                    var arguments = call.GetProperty("function").GetProperty("arguments").GetString() ?? "{}";
                    var id = call.GetProperty("id").GetString() ?? Guid.NewGuid().ToString("N");
                    var result = await runTool(name, arguments);
                    used.Add(name);
                    messages.Add(new Dictionary<string, object?>
                    {
                        ["role"] = "tool",
                        ["tool_call_id"] = id,
                        ["content"] = result
                    });
                }
                continue;
            }

            var text = message.TryGetProperty("content", out var content) ? content.GetString() : null;
            if (string.IsNullOrWhiteSpace(text))
                throw new InvalidOperationException("The model returned no text.");
            return new AssistantCompletion(text.Trim(), used, _options.Provider ?? "openai-compatible");
        }

        throw new InvalidOperationException("The model kept asking for tools without answering.");
    }

    private JsonObject GenerationConfig()
    {
        var config = new JsonObject
        {
            ["temperature"] = _options.Temperature,
            ["maxOutputTokens"] = 1200
        };
        if (!string.IsNullOrWhiteSpace(_options.ThinkingLevel))
            config["thinkingConfig"] = new JsonObject { ["thinkingLevel"] = _options.ThinkingLevel!.ToLowerInvariant() };
        return config;
    }

    private static string Trim(string value) => value.Length <= 400 ? value : value[..400] + "…";
}
