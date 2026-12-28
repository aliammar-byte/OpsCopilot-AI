using OpsCopilot.Api;
using OpsCopilot.Domain;
using ClosedXML.Excel;

namespace OpsCopilot.UnitTests;

public sealed class ReportFilesTests
{
    [Fact]
    public void ExportsActualRecordToPdfAndExcel()
    {
        OperationalRecord[] records = [new ExpenseRecord { WorkspaceId = Guid.NewGuid(), Title = "Train fare", Amount = 42, Status = "approved" }];
        var pdf = ReportFiles.Pdf(records);
        var pdfText = System.Text.Encoding.ASCII.GetString(pdf);
        Assert.StartsWith("%PDF", pdfText);
        Assert.DoesNotContain("/Length 0>> stream", pdfText);
        var excel = ReportFiles.Excel(records);
        Assert.Equal((byte)'P', excel[0]);
        Assert.Equal((byte)'K', excel[1]);
        using var workbook = new XLWorkbook(new MemoryStream(excel));
        Assert.Equal("Train fare", workbook.Worksheet("Operations").Cell(2, 2).GetString());
        Assert.Equal(42, workbook.Worksheet("Operations").Cell(2, 4).GetDouble());
    }
}
