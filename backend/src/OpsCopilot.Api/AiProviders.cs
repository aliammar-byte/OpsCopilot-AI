using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.SemanticKernel.ChatCompletion;

namespace OpsCopilot.Api;

public sealed record ChatResult(string Content, int InputTokens, int OutputTokens, string Provider, string Model);
public enum ChatOutputFormat { Text, ActionPlan, WorkflowPlan, GroundedAnswer }

public static class AiProviderFailures
{
    public static int StatusCode(Exception error) =>
        error is HttpRequestException { StatusCode: System.Net.HttpStatusCode.TooManyRequests } ? 429 : 503;

    public static bool IsUnavailable(Exception error, CancellationToken requestToken) =>
        error is HttpRequestException or InvalidOperationException or JsonException or KeyNotFoundException ||
        error is OperationCanceledException && !requestToken.IsCancellationRequested;
}

public interface IChatProvider
{
    Task<ChatResult> CompleteAsync(ChatHistory history, CancellationToken cancellationToken, ChatOutputFormat outputFormat = ChatOutputFormat.Text);
}

public sealed class ConfiguredChatProvider(HttpClient client, IConfiguration configuration) : IChatProvider
{
    public async Task<ChatResult> CompleteAsync(ChatHistory history, CancellationToken cancellationToken, ChatOutputFormat outputFormat = ChatOutputFormat.Text)
    {
        var provider = configuration["Ai:Provider"]?.ToLowerInvariant();
        var maxOutputTokens = int.TryParse(configuration["Ai:MaxOutputTokens"], out var configuredMax)
            ? Math.Clamp(configuredMax, 64, 2048) : 700;
        var messages = history.Select(message => new { role = message.Role.ToString().ToLowerInvariant(), content = message.Content }).ToArray();
        if (provider == "cloudflare")
        {
            var account = configuration["Ai:Cloudflare:AccountId"];
            var token = configuration["Ai:Cloudflare:ApiToken"];
            if (string.IsNullOrWhiteSpace(account) || string.IsNullOrWhiteSpace(token))
                throw new InvalidOperationException("Cloudflare AI credentials are not configured.");
            const string model = "@cf/meta/llama-3.3-70b-instruct-fp8-fast";
            using var request = new HttpRequestMessage(HttpMethod.Post, $"https://api.cloudflare.com/client/v4/accounts/{Uri.EscapeDataString(account)}/ai/v1/chat/completions");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var schema = AiOutputSchemas.For(outputFormat);
            request.Content = schema is null
                ? JsonContent.Create(new { model, messages, max_completion_tokens = maxOutputTokens, stream = false })
                : JsonContent.Create(new
                {
                    model,
                    messages,
                    max_completion_tokens = maxOutputTokens,
                    stream = false,
                    response_format = new { type = "json_schema", json_schema = schema.Value }
                });
            using var response = await client.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();
            using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
            var root = json.RootElement;
            var content = root.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
            if (string.IsNullOrWhiteSpace(content)) throw new InvalidOperationException("The AI provider returned an empty response.");
            var usage = root.TryGetProperty("usage", out var value) ? value : default;
            return new ChatResult(content, TokenCount(usage, "prompt_tokens"), TokenCount(usage, "completion_tokens"), provider, model);
        }
        if (provider == "ollama")
        {
            var baseUrl = configuration["Ai:Ollama:BaseUrl"] ?? "http://localhost:11434";
            var model = configuration["Ai:Ollama:Model"];
            if (string.IsNullOrWhiteSpace(model)) throw new InvalidOperationException("Ai:Ollama:Model is required.");
            using var response = await client.PostAsJsonAsync(new Uri(new Uri(baseUrl.TrimEnd('/') + "/"), "api/chat"),
                new
                {
                    model,
                    messages,
                    stream = false,
                    think = false,
                    format = AiOutputSchemas.For(outputFormat),
                    options = new { num_predict = maxOutputTokens, temperature = outputFormat == ChatOutputFormat.Text ? 0.2 : 0.0, seed = 42 }
                }, cancellationToken);
            response.EnsureSuccessStatusCode();
            using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
            var root = json.RootElement;
            var content = root.GetProperty("message").GetProperty("content").GetString();
            if (string.IsNullOrWhiteSpace(content)) throw new InvalidOperationException("The AI provider returned an empty response.");
            return new ChatResult(content, TokenCount(root, "prompt_eval_count"), TokenCount(root, "eval_count"), provider, model);
        }
        throw new InvalidOperationException("Configure Ai:Provider as cloudflare or ollama before using AI.");
    }

    private static int TokenCount(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var count) && count.TryGetInt32(out var value) ? Math.Max(0, value) : 0;
}
