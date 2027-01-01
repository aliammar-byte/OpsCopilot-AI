using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.IO.Compression;
using System.Xml;
using UglyToad.PdfPig;

namespace OpsCopilot.Api;

public interface IEmbeddingProvider
{
    Task<float[]> EmbedAsync(string text, CancellationToken cancellationToken);
}

public sealed class ConfiguredEmbeddingProvider(HttpClient client, IConfiguration configuration) : IEmbeddingProvider
{
    public async Task<float[]> EmbedAsync(string text, CancellationToken cancellationToken)
    {
        var provider = configuration["Ai:Provider"]?.ToLowerInvariant();
        if (provider == "cloudflare")
        {
            var account = configuration["Ai:Cloudflare:AccountId"];
            var token = configuration["Ai:Cloudflare:ApiToken"];
            if (string.IsNullOrWhiteSpace(account) || string.IsNullOrWhiteSpace(token)) throw new InvalidOperationException("Cloudflare embedding credentials are not configured.");
            using var request = new HttpRequestMessage(HttpMethod.Post, $"https://api.cloudflare.com/client/v4/accounts/{Uri.EscapeDataString(account)}/ai/v1/embeddings");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Content = JsonContent.Create(new { model = "@cf/baai/bge-base-en-v1.5", input = text });
            using var response = await client.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();
            using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
            return ParseVector(json.RootElement.GetProperty("data")[0].GetProperty("embedding"));
        }
        if (provider == "ollama")
        {
            var baseUrl = configuration["Ai:Ollama:BaseUrl"] ?? "http://localhost:11434";
            var model = configuration["Ai:Ollama:EmbeddingModel"];
            if (string.IsNullOrWhiteSpace(model)) throw new InvalidOperationException("Ai:Ollama:EmbeddingModel is required.");
            using var response = await client.PostAsJsonAsync(new Uri(new Uri(baseUrl.TrimEnd('/') + "/"), "api/embed"), new { model, input = text }, cancellationToken);
            response.EnsureSuccessStatusCode();
            using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
            return ParseVector(json.RootElement.GetProperty("embeddings")[0]);
        }
        throw new InvalidOperationException("Configure Ai:Provider before using document retrieval.");
    }

    private static float[] ParseVector(JsonElement array)
    {
        var vector = array.EnumerateArray().Select(x => x.GetSingle()).ToArray();
        if (vector.Length is < 64 or > 4096 || vector.Any(x => !float.IsFinite(x))) throw new InvalidOperationException("Embedding provider returned an invalid vector.");
        return vector;
    }
}

public sealed class DocumentExtractor(HttpClient client, IConfiguration configuration)
{
    public async Task<string> ExtractAsync(string fileName, byte[] content, CancellationToken cancellationToken)
    {
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        if (extension == ".txt")
        {
            var text = new UTF8Encoding(false, true).GetString(content);
            if (text.Contains('\0')) throw new InvalidDataException("Text file contains binary content.");
            return text;
        }
        var valid = extension == ".pdf" && content.AsSpan().StartsWith("%PDF-"u8) ||
            extension == ".docx" && content.AsSpan().StartsWith(new byte[] { 0x50, 0x4B, 0x03, 0x04 });
        if (!valid) throw new InvalidDataException("File content does not match its extension.");
        if (configuration["Documents:Extractor"] == "native")
            return extension == ".pdf" ? ExtractPdf(content) : ExtractDocx(content);
        var tikaUrl = configuration["Documents:TikaUrl"] ?? "http://localhost:9998";
        using var request = new HttpRequestMessage(HttpMethod.Put, new Uri(new Uri(tikaUrl.TrimEnd('/') + "/"), "tika"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/plain"));
        request.Content = new ByteArrayContent(content);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue(extension == ".pdf" ? "application/pdf" : "application/vnd.openxmlformats-officedocument.wordprocessingml.document");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        var textResult = await response.Content.ReadAsStringAsync(cancellationToken);
        if (textResult.Length > 200_000) throw new InvalidDataException("Extracted text exceeds the limit.");
        return textResult;
    }

    private static string ExtractPdf(byte[] content)
    {
        try
        {
            using var document = PdfDocument.Open(content);
            if (document.NumberOfPages > 100) throw new InvalidDataException("PDF has too many pages.");
            var result = new StringBuilder();
            foreach (var page in document.GetPages())
            {
                result.AppendLine(page.Text);
                if (result.Length > 200_000) throw new InvalidDataException("Extracted text exceeds the limit.");
            }
            return result.ToString();
        }
        catch (InvalidDataException) { throw; }
        catch (Exception error) when (error is not OutOfMemoryException)
        { throw new InvalidDataException("PDF text extraction failed.", error); }
    }

    private static string ExtractDocx(byte[] content)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(content), ZipArchiveMode.Read);
            if (zip.Entries.Sum(x => x.Length) > 5_000_000) throw new InvalidDataException("DOCX expands beyond the limit.");
            var entry = zip.GetEntry("word/document.xml") ?? throw new InvalidDataException("DOCX has no document text.");
            using var stream = entry.Open();
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            var result = new StringBuilder();
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element || reader.NamespaceURI != "http://schemas.openxmlformats.org/wordprocessingml/2006/main") continue;
                if (reader.LocalName == "t") result.Append(reader.ReadElementContentAsString());
                else if (reader.LocalName is "p" or "br") result.AppendLine();
                else if (reader.LocalName == "tab") result.Append('\t');
                if (result.Length > 200_000) throw new InvalidDataException("Extracted text exceeds the limit.");
            }
            return result.ToString();
        }
        catch (InvalidDataException) { throw; }
        catch (Exception error) when (error is IOException or InvalidOperationException or XmlException)
        { throw new InvalidDataException("DOCX text extraction failed.", error); }
    }
}

public interface IVectorIndex
{
    Task UpsertAsync(Guid workspace, IReadOnlyList<(Guid Id, float[] Vector)> points, CancellationToken cancellationToken);
    Task<Guid[]> SearchAsync(Guid workspace, float[] vector, CancellationToken cancellationToken);
    Task DeleteWorkspaceAsync(Guid workspace, CancellationToken cancellationToken);
}

public sealed class VectorIndex(HttpClient client, IConfiguration configuration) : IVectorIndex
{
    private string Collection(Guid workspace) => "workspace_" + workspace.ToString("N");
    private Uri Url(string path)
    {
        var root = new Uri((configuration["Documents:QdrantUrl"] ?? "http://localhost:6333").TrimEnd('/') + "/");
        if (!root.IsLoopback && !root.Host.Equals("qdrant", StringComparison.OrdinalIgnoreCase) && root.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("External Qdrant endpoints must use HTTPS.");
        return new Uri(root, path);
    }

    public async Task UpsertAsync(Guid workspace, IReadOnlyList<(Guid Id, float[] Vector)> points, CancellationToken ct)
    {
        if (points.Count == 0) return;
        var collection = Collection(workspace);
        using var check = await client.GetAsync(Url($"collections/{collection}"), ct);
        if (check.StatusCode == HttpStatusCode.NotFound)
        {
            using var create = await client.PutAsJsonAsync(Url($"collections/{collection}"), new { vectors = new { size = points[0].Vector.Length, distance = "Cosine" } }, ct);
            create.EnsureSuccessStatusCode();
        }
        else check.EnsureSuccessStatusCode();
        var payload = points.Select(point => new { id = point.Id, vector = point.Vector }).ToArray();
        using var response = await client.PutAsJsonAsync(Url($"collections/{collection}/points?wait=true"), new { points = payload }, ct);
        response.EnsureSuccessStatusCode();
    }

    public async Task<Guid[]> SearchAsync(Guid workspace, float[] vector, CancellationToken ct)
    {
        using var response = await client.PostAsJsonAsync(Url($"collections/{Collection(workspace)}/points/query"), new { query = vector, limit = 5, with_payload = false }, ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return [];
        response.EnsureSuccessStatusCode();
        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        return json.RootElement.GetProperty("result").GetProperty("points").EnumerateArray()
            .Select(x => x.GetProperty("id").GetGuid()).ToArray();
    }

    public async Task DeleteWorkspaceAsync(Guid workspace, CancellationToken ct)
    {
        using var response = await client.DeleteAsync(Url($"collections/{Collection(workspace)}"), ct);
        if (response.StatusCode != HttpStatusCode.NotFound) response.EnsureSuccessStatusCode();
    }
}

public static class TextChunks
{
    public static IReadOnlyList<string> Split(string text)
    {
        var clean = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (clean.Length > 200_000) throw new InvalidDataException("Extracted text exceeds the limit.");
        var chunks = new List<string>();
        for (var offset = 0; offset < clean.Length; offset += 1000)
            chunks.Add(clean.Substring(offset, Math.Min(1200, clean.Length - offset)));
        return chunks;
    }
}
