using OpsCopilot.Api;

namespace OpsCopilot.UnitTests;

public sealed class AiProviderFailuresTests
{
    [Fact]
    public void ProviderTimeoutIsUnavailable()
    {
        Assert.True(AiProviderFailures.IsUnavailable(new TaskCanceledException("timeout"), CancellationToken.None));
    }

    [Fact]
    public void CallerCancellationIsNotProviderFailure()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        Assert.False(AiProviderFailures.IsUnavailable(new TaskCanceledException("cancelled"), source.Token));
    }
}
