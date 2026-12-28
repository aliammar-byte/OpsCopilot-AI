using OpsCopilot.Api;

namespace OpsCopilot.UnitTests;

public sealed class PredictiveModelsTests
{
    [Fact]
    public void ForecastReturnsSevenNonnegativeDaysFromSufficientHistory()
    {
        var values = Enumerable.Range(0, 90).Select(day => (float)(5 + day % 7)).ToArray();
        var result = PredictiveModels.Forecast(values);
        Assert.Equal(7, result.Length);
        Assert.All(result, value => Assert.True(float.IsFinite(value) && value >= 0));
    }

    [Fact]
    public void SpikeDetectorReturnsOneFlagPerExpense()
    {
        var values = Enumerable.Range(0, 40).Select(day => day == 39 ? 1000f : 25f).ToArray();
        Assert.Equal(values.Length, PredictiveModels.ExpenseSpikes(values).Length);
    }
}
