using System.Text;
using OpsCopilot.Application;

namespace OpsCopilot.UnitTests;

public sealed class ImportFilesTests
{
    [Theory]
    [InlineData("department")]
    [InlineData("employee")]
    [InlineData("leave")]
    [InlineData("product")]
    [InlineData("supplier")]
    [InlineData("purchase")]
    [InlineData("expense")]
    [InlineData("task")]
    [InlineData("policy")]
    [InlineData("document")]
    public void ReadsEveryModule(string kind)
    {
        var rows = ImportFiles.Parse(Encoding.UTF8.GetBytes($"version,kind,externalId,title\r\n1,{kind},row-1,Example"), "csv");
        Assert.Equal(kind, Assert.Single(rows).Kind);
    }

    [Fact]
    public void ReadsQuotedMultilineAndEscapedQuotes()
    {
        var rows = ImportFiles.Parse(Encoding.UTF8.GetBytes("version,kind,externalId,title,description\n1,task,t-1,\"A, B\",\"line 1\nline \"\"2\"\"\""), "csv");
        Assert.Equal("A, B", rows[0].Data.Title);
        Assert.Equal("line 1\nline \"2\"", rows[0].Data.Description);
    }

    [Theory]
    [InlineData("version,kind,externalId,title\n1,task,t-1,\"unfinished")]
    [InlineData("version,kind,externalId,title\n1,task,t-1,\"closed\"bad")]
    [InlineData("version,kind,externalId,title\n1,task,t-1,x\n1,task,t-1,y")]
    [InlineData("version,kind,externalId,title,status\n1,task,t-1,x,approved")]
    [InlineData("version,kind,externalId,title\n2,task,t-1,x")]
    public void RejectsMalformedAndDuplicateRows(string csv) => Assert.Throws<FormatException>(() => ImportFiles.Parse(Encoding.UTF8.GetBytes(csv), "csv"));

    [Fact]
    public void RejectsInvalidEncodingAndOversizedFiles()
    {
        Assert.Throws<FormatException>(() => ImportFiles.Parse([0xff], "csv"));
        Assert.Throws<FormatException>(() => ImportFiles.Parse(new byte[ImportFiles.MaxBytes + 1], "json"));
    }

    [Fact]
    public void RejectsServerOwnedJsonFields() => Assert.Throws<FormatException>(() => ImportFiles.Parse(Encoding.UTF8.GetBytes("""{"version":1,"rows":[{"kind":"task","externalId":"one","data":{"title":"X","status":"approved"}}]}"""), "json"));
    [Fact]
    public void RejectsTooManyRowsAndPreservesOriginalRowNumbers()
    {
        var csv = "version,kind,externalId,title\n" + string.Join("\n", Enumerable.Range(0, 1001).Select(i => $"1,task,id-{i},Title"));
        Assert.Throws<FormatException>(() => ImportFiles.Parse(Encoding.UTF8.GetBytes(csv), "csv"));
        var rows = ImportFiles.Parse(Encoding.UTF8.GetBytes("""{"version":1,"rows":[{"number":51,"kind":"task","externalId":"one","data":{"title":"X"}}]}"""), "json");
        Assert.Equal(51, rows[0].Number);
    }

    [Fact]
    public void LargeSampleFilesAreValidEquivalentAndUnique()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "frontend", "public", "import-samples", "v1"))) root = root.Parent;
        Assert.NotNull(root);
        var folder = Path.Combine(root.FullName, "frontend", "public", "import-samples", "v1");
        var allIds = new HashSet<string>(); var allTitles = new HashSet<string>();
        var codes = new HashSet<string>(); var emails = new HashSet<string>();
        foreach (var file in Directory.GetFiles(folder, "*.json").Where(x => !x.EndsWith("manifest.json")))
        {
            var json = ImportFiles.Parse(File.ReadAllBytes(file), "json");
            var csv = ImportFiles.Parse(File.ReadAllBytes(Path.ChangeExtension(file, ".csv")), "csv");
            Assert.Equal(1000, json.Count); Assert.Equal(json, csv);
            var byId = json.ToDictionary(row => row.ExternalId);
            foreach (var row in json)
            {
                Assert.True(allIds.Add(row.ExternalId)); Assert.True(allTitles.Add(row.Data.Title));
                if (row.Data.Code is not null) Assert.True(codes.Add(row.Data.Code));
                if (row.Data.ContactEmail is not null) Assert.True(emails.Add(row.Data.ContactEmail));
                var d = row.Data;
                Assert.Null(RecordKinds.ValidateFields(row.Kind, d.Title, d.Description, d.Amount, d.Quantity));
                Assert.Null(RecordKinds.ValidateModuleFields(row.Kind, d.Code, d.ContactEmail, d.StartOn, d.EndOn, d.DueOn, d.OccurredOn, d.ReorderLevel));
                Assert.Null(RecordKinds.ValidateDetailFields(row.Kind, d.CostCenter, d.JobTitle, d.Reason, d.Unit, d.Phone, d.NeededOn, d.Category, d.Priority));
                if (row.RelatedExternalId is not null) Assert.Equal(RecordKinds.RelatedKind(row.Kind), byId[row.RelatedExternalId].Kind);
            }
        }
        Assert.Equal(11000, allIds.Count);
    }

}
