using System.Text.Json;

namespace OpsCopilot.Application;

public sealed record GroundedAnswer(string Answer, IReadOnlyList<int> SourceNumbers);

public static class GroundedAnswerParser
{
    public static GroundedAnswer Parse(string response, IReadOnlyList<string> passages)
    {
        if (response.Length > 12000) throw new InvalidDataException("Answer exceeds the allowed length.");
        using var json = JsonDocument.Parse(response);
        var root = json.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("answer", out var answerElement) ||
            answerElement.ValueKind != JsonValueKind.String || !root.TryGetProperty("evidence", out var evidence) ||
            evidence.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Answer must contain text and evidence.");
        var answer = answerElement.GetString()?.Trim();
        if (string.IsNullOrWhiteSpace(answer) || answer.Length > 4000)
            throw new InvalidDataException("Answer text is invalid.");
        var numbers = new HashSet<int>();
        foreach (var item in evidence.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("sourceNumber", out var numberElement) ||
                !numberElement.TryGetInt32(out var number) || number < 1 || number > passages.Count ||
                !item.TryGetProperty("quote", out var quoteElement) || quoteElement.ValueKind != JsonValueKind.String)
                throw new InvalidDataException("Evidence source is invalid.");
            var quote = quoteElement.GetString()?.Trim();
            if (string.IsNullOrWhiteSpace(quote) || quote.Length < 8 || quote.Length > 300 ||
                !passages[number - 1].Contains(quote, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Evidence quote was not found in its source passage.");
            numbers.Add(number);
        }
        if (numbers.Count == 0) throw new InvalidDataException("Answer has no verifiable evidence.");
        foreach (var citation in System.Text.RegularExpressions.Regex.Matches(answer, @"\[(\d+)\]")
            .Cast<System.Text.RegularExpressions.Match>())
        {
            if (!int.TryParse(citation.Groups[1].Value, out var number) || !numbers.Contains(number))
                throw new InvalidDataException("Answer contains an unsupported citation.");
        }
        if (!numbers.Any(number => answer.Contains($"[{number}]", StringComparison.Ordinal)))
            answer = $"{answer.TrimEnd().TrimEnd('.')} [{numbers.Min()}].";
        return new GroundedAnswer(answer, numbers.Order().ToArray());
    }
}
