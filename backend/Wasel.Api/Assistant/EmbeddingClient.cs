using System.Net.Http.Json;
using System.Text.Json;

namespace Wasel.Api.Assistant;

/// <summary>
/// Gemini embeddings through the same key the chat model uses. When no key is configured the client
/// reports IsConfigured false and the document search falls back to keyword matching, so the feature
/// degrades to something useful instead of failing.
/// </summary>
public sealed class EmbeddingClient
{
    public const string Model = "text-embedding-004";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(45) };
    private readonly LanguageModelOptions _options;

    public EmbeddingClient(LanguageModelOptions options) => _options = options;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(_options.ApiKey) &&
        (string.IsNullOrWhiteSpace(_options.Provider) || _options.IsGemini) &&
        !string.IsNullOrWhiteSpace(_options.Model ?? "x");

    public async Task<List<double[]>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken ct = default)
    {
        var results = new List<double[]>();
        if (!IsConfigured) return results;
        var url = $"https://generativelanguage.googleapis.com/v1beta/models/{Model}:batchEmbedContents?key={_options.ApiKey}";
        var payload = new
        {
            requests = texts.Select(t => new
            {
                model = $"models/{Model}",
                content = new { parts = new[] { new { text = t } } }
            })
        };
        try
        {
            using var response = await Http.PostAsJsonAsync(url, payload, ct);
            if (!response.IsSuccessStatusCode) return results;
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            if (!doc.RootElement.TryGetProperty("embeddings", out var embeddings)) return results;
            foreach (var item in embeddings.EnumerateArray())
            {
                if (!item.TryGetProperty("values", out var values)) continue;
                results.Add(values.EnumerateArray().Select(v => v.GetDouble()).ToArray());
            }
        }
        catch
        {
            return new List<double[]>();
        }
        return results;
    }
}
