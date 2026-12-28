using System.Text.Json;

namespace OpsCopilot.Application;

public sealed record WorkflowPlan(string Title, string Trigger, string? Cron, string TimeZone, string Condition, int Threshold, string Action, int MaxRunsPerDay)
{
    public static bool TryParse(string json, out WorkflowPlan? plan)
    {
        plan = null;
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var title = root.GetProperty("title").GetString()?.Trim();
            var triggerValue = root.GetProperty("trigger");
            var conditionValue = root.GetProperty("condition");
            var actionValue = root.GetProperty("action");
            var trigger = Kind(triggerValue);
            var condition = Kind(conditionValue);
            var action = Kind(actionValue);
            var threshold = root.TryGetProperty("threshold", out var thresholdValue) && thresholdValue.ValueKind == JsonValueKind.Number
                ? thresholdValue.GetInt32() : conditionValue.ValueKind == JsonValueKind.Object && conditionValue.TryGetProperty("threshold", out var nestedThreshold)
                    ? nestedThreshold.GetInt32() : 0;
            var zone = root.TryGetProperty("timeZone", out var zoneValue) ? zoneValue.GetString() : "UTC";
            var cron = root.TryGetProperty("cron", out var cronValue) && cronValue.ValueKind != JsonValueKind.Null ? cronValue.GetString() :
                triggerValue.ValueKind == JsonValueKind.Object && triggerValue.TryGetProperty("cron", out var nestedCron) ? nestedCron.GetString() : null;
            var maxRuns = root.TryGetProperty("maxRunsPerDay", out var limitValue) ? limitValue.GetInt32() : 5;
            if (string.IsNullOrWhiteSpace(title) || title.Length > 160 || trigger is not ("schedule" or "event") ||
                condition is not ("low_stock" or "overdue_approval") || action is not ("prepare_purchase" or "create_task" or "notify") ||
                threshold is < 1 or > 10000 || maxRuns is < 1 or > 24 || string.IsNullOrWhiteSpace(zone) || zone.Length > 100 ||
                (trigger == "schedule" && (string.IsNullOrWhiteSpace(cron) || cron.Length > 100)) ||
                (trigger == "event" && cron is not null) || (action == "prepare_purchase" && condition != "low_stock")) return false;
            plan = new WorkflowPlan(title, trigger, cron, zone, condition, threshold, action, maxRuns);
            return true;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException or FormatException) { return false; }
    }

    private static string? Kind(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Object when value.TryGetProperty("type", out var nested) && nested.ValueKind == JsonValueKind.String => nested.GetString(),
        _ => null
    };
}
