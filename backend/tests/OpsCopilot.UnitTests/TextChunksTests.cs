using OpsCopilot.Api;

namespace OpsCopilot.UnitTests;

public sealed class TextChunksTests
{
    [Fact]
    public void SplitsLongTextIntoOverlappingChunks()
    {
        var chunks = TextChunks.Split(new string('a', 1500));
        Assert.Equal(2, chunks.Count);
        Assert.Equal(1200, chunks[0].Length);
        Assert.Equal(500, chunks[1].Length);
    }
}
