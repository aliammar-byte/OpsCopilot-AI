using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace OpsCopilot.Application;

/// <summary>Parses bounded, versioned import files without accepting server-owned fields.</summary>
public static class ImportFiles
{
    public const int Version = 1;
    public const int MaxBytes = 2 * 1024 * 1024;
    public const int MaxRows = 1000;
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
    public sealed record Row(int Number, string Kind, string ExternalId, CreateRecord Data, string? RelatedExternalId = null);
    public sealed record Envelope(int Version, Row[] Rows);
    public static readonly string[] Columns = ["version", "kind", "externalId", "relatedExternalId", "title", "description", "amount", "quantity", "ownerId", "relatedRecordId", "code", "contactEmail", "startOn", "endOn", "dueOn", "occurredOn", "reorderLevel", "costCenter", "jobTitle", "reason", "unit", "phone", "neededOn", "category", "priority"];

    public static IReadOnlyList<Row> Parse(byte[] bytes, string format)
    {
        if (bytes.Length > MaxBytes) throw new FormatException($"File exceeds {MaxBytes} bytes.");
        string text;
        try { text = new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF'); }
        catch (DecoderFallbackException) { throw new FormatException("File must contain valid UTF-8 text."); }
        Row[] rows;
        try
        {
            if (format == "json")
            {
                var envelope = JsonSerializer.Deserialize<Envelope>(text, Options) ?? throw new FormatException("Expected an import envelope.");
                if (envelope.Version != Version) throw new FormatException("Unsupported template version.");
                rows = envelope.Rows ?? throw new FormatException("Rows are required.");
                rows = rows.Select((row, index) => row is null ? throw new FormatException($"Row {index + 1} is null.") : row with { Number = row.Number is > 0 and <= MaxRows ? row.Number : index + 1 }).ToArray();
            }
            else if (format == "csv") rows = ParseCsv(text);
            else throw new FormatException("Only CSV and JSON are supported.");
        }
        catch (JsonException error) { throw new FormatException($"Invalid field format at {error.Path}."); }
        if (rows.Length is < 1 or > MaxRows) throw new FormatException($"Provide between 1 and {MaxRows} rows.");
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (row.Kind is null || !RecordKinds.Allowed.Contains(row.Kind) || row.Kind != row.Kind.ToLowerInvariant()) throw new FormatException($"Row {row.Number}: unknown module.");
            if (string.IsNullOrWhiteSpace(row.ExternalId) || row.ExternalId.Length > 100 || !row.ExternalId.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')) throw new FormatException($"Row {row.Number}: externalId must contain 1-100 ASCII letters, digits, dots, underscores or hyphens.");
            if (!keys.Add(row.Kind + ":" + row.ExternalId)) throw new FormatException($"Row {row.Number}: duplicate externalId in module.");
            if (row.Data is null) throw new FormatException($"Row {row.Number}: data is required.");
        }
        return rows;
    }

    private static Row[] ParseCsv(string text)
    {
        var records = Csv(text);
        if (records.Count < 2) throw new FormatException("CSV requires a header and data rows.");
        var header = records[0];
        if (header.Distinct(StringComparer.Ordinal).Count() != header.Length || header.Any(x => !Columns.Contains(x))) throw new FormatException("CSV contains duplicate or unknown columns.");
        if (new[] { "version", "kind", "externalId", "title" }.Any(x => !header.Contains(x))) throw new FormatException("CSV requires version, kind, externalId and title columns.");
        return records.Skip(1).Select((cells, index) =>
        {
            if (cells.Length != header.Length) throw new FormatException($"Row {index + 1}: column count does not match header.");
            var values = header.Zip(cells).ToDictionary(x => x.First, x => x.Second);
            if (values["version"] != "1") throw new FormatException($"Row {index + 1}: unsupported version.");
            var data = new JsonObject();
            foreach (var pair in values.Where(x => x.Key is not ("version" or "kind" or "externalId" or "relatedExternalId") && x.Value != ""))
            {
                if (pair.Key is "amount" or "quantity" or "reorderLevel")
                {
                    try { data[pair.Key] = JsonNode.Parse(pair.Value); }
                    catch (JsonException) { throw new FormatException($"Row {index + 1}: {pair.Key} must be a JSON-format number."); }
                }
                else data[pair.Key] = pair.Value;
            }
            return new Row(index + 1, values["kind"], values["externalId"], data.Deserialize<CreateRecord>(Options)!, string.IsNullOrWhiteSpace(values.GetValueOrDefault("relatedExternalId")) ? null : values["relatedExternalId"]);
        }).ToArray();
    }

    private static List<string[]> Csv(string text)
    {
        var rows = new List<string[]>(); var fields = new List<string>(); var field = new StringBuilder();
        var quoted = false; var closed = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                else if (c == '"') { quoted = false; closed = true; }
                else field.Append(c);
                continue;
            }
            if (c == '"' && field.Length == 0 && !closed) { quoted = true; continue; }
            if (c is ',' or '\r' or '\n')
            {
                fields.Add(field.ToString()); field.Clear(); closed = false;
                if (c != ',')
                {
                    rows.Add(fields.ToArray()); fields.Clear();
                    if (rows.Count > MaxRows + 1) throw new FormatException("Too many CSV rows.");
                    if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                }
            }
            else if (closed || c == '"') throw new FormatException("Malformed CSV quoting.");
            else field.Append(c);
        }
        if (quoted) throw new FormatException("Unclosed CSV quote.");
        if (field.Length > 0 || fields.Count > 0 || closed) { fields.Add(field.ToString()); rows.Add(fields.ToArray()); }
        return rows;
    }
}
