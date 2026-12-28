using OpsCopilot.Application;

namespace OpsCopilot.UnitTests;

public sealed class AiActionPlanTests
{
    [Theory]
    [InlineData("{\"action\":\"run_shell\",\"title\":\"Bad\"}")]
    [InlineData("{\"action\":\"prepare_purchase\",\"title\":\"Chairs\",\"quantity\":-1}")]
    [InlineData("```json {\"action\":\"create_task\",\"title\":\"Bad\"} ```")]
    public void RejectsUnsafeOrInvalidOutput(string json) => Assert.False(AiActionPlan.TryParse(json, out _));

    [Fact]
    public void AcceptsAllowlistedPurchase() => Assert.True(AiActionPlan.TryParse("{\"action\":\"prepare_purchase\",\"title\":\"Chairs\",\"quantity\":5}", out _));
}
