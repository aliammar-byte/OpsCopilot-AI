using OpsCopilot.Application;

namespace OpsCopilot.UnitTests;

public sealed class RecordKindsTests
{
    [Theory]
    [InlineData("leave")]
    [InlineData("purchase")]
    [InlineData("expense")]
    public void SensitiveRecordsRequireApproval(string kind) => Assert.True(RecordKinds.RequiresApproval(kind));

    [Fact]
    public void TasksDoNotRequireApproval() => Assert.False(RecordKinds.RequiresApproval("task"));

    [Fact]
    public void UnknownKindsAreNotAllowed() => Assert.DoesNotContain("arbitrary", RecordKinds.Allowed);
}
