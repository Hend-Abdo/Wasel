using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Wasel.Api.Assistant;

/// <summary>
/// Where the assistant's model comes from. Nothing here has a default that reaches a provider: with no
/// key the assistant uses the deterministic router instead. Any provider that speaks the OpenAI chat
/// completions shape works by setting BaseUrl, Model and ApiKey (OpenAI, Azure OpenAI, OpenRouter,
/// Groq, Together, Mistral, a local Ollama or vLLM endpoint).
/// </summary>
public sealed class LanguageModelOptions
{
    public string? Provider { get; set; }
    public string? BaseUrl { get; set; }
    public string? Model { get; set; }
    public string? ApiKey { get; set; }
    public double Temperature { get; set; } = 0.1;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ApiKey) &&
        !string.IsNullOrWhiteSpace(BaseUrl) &&
        !string.IsNullOrWhiteSpace(Model);
}

public sealed record AssistantCompletion(string Text, IReadOnlyList<string> ToolsUsed);

/// <summary>
/// A small tool-calling client. It sends the tool definitions the assistant exposes, runs whichever
/// tool the model asks for, sends the result back, and returns the model's final text. The model never
/// sees the database: it sees the JSON a tool returned.
/// </summary>
public sealed class LanguageModelClient
{
    private readonly HttpClient _http;
    private readonly LanguageModelOptions _options;

    public LanguageModelClient(HttpClient http, LanguageModelOptions options)
    {
        _http = http;
        _options = options;
    }

    public bool IsConfigured => _options.IsConfigured;

    public string Description => _options.IsConfigured
        ? $"{(_options.Provider ?? "openai-compatible")} / {_options.Model}"
        : "none - deterministic router";

    public async Task<AssistantCompletion> CompleteAsync(string system, string question,
        IReadOnlyList<AssistantTool> tools, Func<string, string, Task<string>> runTool, CancellationToken ct)
    {
        if (!_options.IsConfigured)
            throw new InvalidOperationException("No model is configured.");

        var baseUrl = _options.BaseUrl!.TrimEnd('/');
        // Dictionaries rather than anonymous types: the payload shape (role, content, tool_calls,
        // tool_call_id) stays explicit and serialises predictably whatever the provider echoes back.
        var messages = new List<Dictionary<string, object?>>
        {
            new() { ["role"] = "system", ["content"] = system },
            new() { ["role"] = "user", ["content"] = question }
        };
        var used = new List<string>();

        for (var round = 0; round < 3; round++)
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
                            properties = t.Parameters.ToDictionary(p => p, _ => new { type = "string" }),
                            required = Array.Empty<string>()
                        }
                    }
                }).ToArray(),
                tool_choice = "auto"
            };

            using var request = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/chat/completions")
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
            return new AssistantCompletion(text.Trim(), used);
        }

        throw new InvalidOperationException("The model kept asking for tools without answering.");
    }

    private static string Trim(string value) => value.Length <= 400 ? value : value[..400] + "…";
}
