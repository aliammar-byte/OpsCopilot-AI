using OpsCopilot.Application;

namespace OpsCopilot.UnitTests;

public sealed class GroundedAnswerTests
{
    private static readonly string[] Passages = ["The travel policy permits train travel under 500 dollars."];

    [Fact]
    public void AcceptsQuotedEvidenceFromItsSource()
    {
        var result = GroundedAnswerParser.Parse("""{"answer":"Train travel is permitted [1].","evidence":[{"sourceNumber":1,"quote":"train travel under 500 dollars"}]}""", Passages);
        Assert.Equal("Train travel is permitted [1].", result.Answer);
        Assert.Equal([1], result.SourceNumbers);
    }

    [Fact]
    public void AddsCitationForVerifiedEvidenceWhenModelOmitsIt()
    {
        var result = GroundedAnswerParser.Parse("""{"answer":"Train travel is permitted.","evidence":[{"sourceNumber":1,"quote":"train travel under 500 dollars"}]}""", Passages);
        Assert.Equal("Train travel is permitted [1].", result.Answer);
        Assert.Equal([1], result.SourceNumbers);
    }

    [Theory]
    [InlineData("""{"answer":"Train travel is permitted [2].","evidence":[{"sourceNumber":1,"quote":"train travel under 500 dollars"}]}""")]
    [InlineData("""{"answer":"Train travel is permitted [1].","evidence":[{"sourceNumber":1,"quote":"Flights are always reimbursed"}]}""")]
    [InlineData("""{"answer":"Train travel is permitted.","evidence":[]}""")]
    public void RejectsUnsupportedEvidence(string response) =>
        Assert.Throws<InvalidDataException>(() => GroundedAnswerParser.Parse(response, Passages));
}
