using System.Text.Json;

namespace OpsCopilot.Api;

public static class AiOutputSchemas
{
    public static JsonElement? For(ChatOutputFormat format) => format switch
    {
        ChatOutputFormat.Text => null,
        ChatOutputFormat.ActionPlan => Parse(ActionPlan),
        ChatOutputFormat.WorkflowPlan => Parse(WorkflowPlan),
        ChatOutputFormat.GroundedAnswer => Parse(GroundedAnswer),
        _ => throw new ArgumentOutOfRangeException(nameof(format))
    };

    private static JsonElement Parse(string json) => JsonSerializer.Deserialize<JsonElement>(json);

    private const string ActionPlan = """
        {"type":"object","properties":{"action":{"type":"string","enum":["prepare_purchase","create_task","unsupported"]},
        "title":{"type":"string"},"description":{"type":["string","null"]},"amount":{"type":["number","null"]},
        "quantity":{"type":["integer","null"]}},"required":["action","title","description","amount","quantity"],
        "additionalProperties":false}
        """;

    private const string WorkflowPlan = """
        {"type":"object","properties":{"title":{"type":"string"},
        "trigger":{"type":"string","enum":["schedule","event"]},"cron":{"type":["string","null"]},
        "timeZone":{"type":"string"},"condition":{"type":"string","enum":["low_stock","overdue_approval"]},
        "threshold":{"type":"integer"},"action":{"type":"string","enum":["prepare_purchase","create_task","notify"]},
        "maxRunsPerDay":{"type":"integer"}},"required":["title","trigger","cron","timeZone",
        "condition","threshold","action","maxRunsPerDay"],"additionalProperties":false}
        """;

    private const string GroundedAnswer = """
        {"type":"object","properties":{"answer":{"type":"string"},"evidence":{"type":"array",
        "items":{"type":"object","properties":{"sourceNumber":{"type":"integer"},
        "quote":{"type":"string"}},"required":["sourceNumber","quote"],"additionalProperties":false}}},
        "required":["answer","evidence"],"additionalProperties":false}
        """;
}
