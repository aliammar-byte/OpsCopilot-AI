using System.Net;
using Microsoft.Extensions.Configuration;
using OpsCopilot.Api;

namespace OpsCopilot.UnitTests;

public sealed class VectorIndexUrlTests
{
    [Fact]
    public async Task ComposeServiceUsesHttpWhileExternalEndpointRequiresHttps()
    {
        var handler = new CaptureHandler();
        var local = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Documents:QdrantUrl"] = "http://qdrant:6333"
        }).Build();
        var index = new VectorIndex(new HttpClient(handler), local);
        Assert.Empty(await index.SearchAsync(Guid.NewGuid(), [0.1f], CancellationToken.None));
        Assert.Equal("qdrant", handler.RequestUri?.Host);

        var remote = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Documents:QdrantUrl"] = "http://vectors.example.test:6333"
        }).Build();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new VectorIndex(new HttpClient(handler), remote).SearchAsync(Guid.NewGuid(), [0.1f], CancellationToken.None));
    }

    private sealed class CaptureHandler : HttpMessageHandler
    {
        public Uri? RequestUri { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestUri = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
