using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.SemanticKernel.ChatCompletion;
using OpsCopilot.Api;

namespace OpsCopilot.UnitTests;

public sealed class CloudflareProviderTests
{
    [Fact]
    public void ProviderRateLimitRemainsDistinctFromUnavailableService()
    {
        Assert.Equal(429, AiProviderFailures.StatusCode(new HttpRequestException("limited", null, HttpStatusCode.TooManyRequests)));
        Assert.Equal(503, AiProviderFailures.StatusCode(new HttpRequestException("down", null, HttpStatusCode.ServiceUnavailable)));
    }

    [Fact]
    public async Task StructuredRequestUsesFreeJsonModeModelAndSchema()
    {
        var handler = new CapturingHandler();
        var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Ai:Provider"] = "cloudflare",
            ["Ai:Cloudflare:AccountId"] = "test-account",
            ["Ai:Cloudflare:ApiToken"] = "test-token"
        }).Build();
        var history = new ChatHistory();
        history.AddUserMessage("Prepare a task");
        var result = await new ConfiguredChatProvider(new HttpClient(handler), settings)
            .CompleteAsync(history, CancellationToken.None, ChatOutputFormat.ActionPlan);
        Assert.Equal("@cf/meta/llama-3.3-70b-instruct-fp8-fast", result.Model);
        Assert.Equal(4, result.InputTokens);
        using var payload = JsonDocument.Parse(handler.Body!);
        Assert.Equal(result.Model, payload.RootElement.GetProperty("model").GetString());
        var format = payload.RootElement.GetProperty("response_format");
        Assert.Equal("json_schema", format.GetProperty("type").GetString());
        Assert.Equal("object", format.GetProperty("json_schema").GetProperty("type").GetString());
    }

    private sealed class CapturingHandler : HttpMessageHandler
    {
        public string? Body { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"choices":[{"message":{"content":"{\"action\":\"create_task\",\"title\":\"Check stock\"}"}}],"usage":{"prompt_tokens":4,"completion_tokens":8}}""", Encoding.UTF8, "application/json")
            };
        }
    }
}
