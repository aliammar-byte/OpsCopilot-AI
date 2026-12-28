using OpsCopilot.Application;

namespace OpsCopilot.UnitTests;

public sealed class WorkflowPlanTests
{
    [Fact]
    public void RejectsUnrestrictedAction() => Assert.False(WorkflowPlan.TryParse(
        "{\"title\":\"Bad\",\"trigger\":\"event\",\"condition\":\"low_stock\",\"threshold\":10,\"action\":\"run_sql\"}", out _));

    [Fact]
    public void AcceptsScheduledLowStockPlan() => Assert.True(WorkflowPlan.TryParse(
        "{\"title\":\"Monday stock\",\"trigger\":\"schedule\",\"cron\":\"0 0 9 ? * MON\",\"timeZone\":\"UTC\",\"condition\":\"low_stock\",\"threshold\":10,\"action\":\"prepare_purchase\"}", out _));

    [Fact]
    public void AcceptsKnownNestedProviderShape()
    {
        var json = """{"title":"Monday stock","trigger":{"type":"schedule","cron":"0 0 9 ? * MON"},"timeZone":"UTC","condition":{"type":"low_stock","threshold":10},"action":{"type":"prepare_purchase"},"maxRunsPerDay":1}""";
        Assert.True(WorkflowPlan.TryParse(json, out var plan));
        Assert.Equal("schedule", plan!.Trigger);
        Assert.Equal("low_stock", plan.Condition);
        Assert.Equal("prepare_purchase", plan.Action);
    }

    [Fact]
    public void RejectsNestedUnrestrictedAction() => Assert.False(WorkflowPlan.TryParse(
        """{"title":"Bad","trigger":{"type":"event"},"condition":{"type":"low_stock","threshold":10},"action":{"type":"run_sql"}}""", out _));
}
