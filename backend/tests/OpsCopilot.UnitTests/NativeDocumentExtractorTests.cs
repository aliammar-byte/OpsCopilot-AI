using System.IO.Compression;
using System.Text;
using Microsoft.Extensions.Configuration;
using OpsCopilot.Api;
using OpsCopilot.Domain;

namespace OpsCopilot.UnitTests;

public sealed class NativeDocumentExtractorTests
{
    private static DocumentExtractor Create() => new(new HttpClient(), new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Documents:Extractor"] = "native" }).Build());

    [Fact]
    public async Task ExtractsPdfWithoutTika()
    {
        var pdf = ReportFiles.Pdf([new TaskRecord { WorkspaceId = Guid.NewGuid(), Title = "Cloud review", Status = "open" }]);
        var text = await Create().ExtractAsync("report.pdf", pdf, CancellationToken.None);
        Assert.Contains("Cloud review", text);
        await Assert.ThrowsAsync<InvalidDataException>(() => Create().ExtractAsync("broken.pdf", "%PDF-broken"u8.ToArray(), CancellationToken.None));
    }

    [Fact]
    public async Task ExtractsDocxAndRejectsExpansionLimit()
    {
        byte[] MakeDocx(string body)
        {
            using var output = new MemoryStream();
            using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
            using (var writer = new StreamWriter(zip.CreateEntry("word/document.xml").Open(), Encoding.UTF8))
                writer.Write("<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body><w:p><w:r><w:t>" + body + "</w:t></w:r></w:p></w:body></w:document>");
            return output.ToArray();
        }

        Assert.Contains("Travel policy", await Create().ExtractAsync("policy.docx", MakeDocx("Travel policy"), CancellationToken.None));
        await Assert.ThrowsAsync<InvalidDataException>(() => Create().ExtractAsync("large.docx", MakeDocx(new string('x', 5_000_001)), CancellationToken.None));
    }
}
