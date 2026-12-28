using System.Text.Json;

namespace OpsCopilot.Application;

public sealed record AiActionPlan(string Action, string Title, string? Description, decimal? Amount, int? Quantity)
{
    public static bool TryParse(string json, out AiActionPlan? plan)
    {
        plan = null;
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("action", out var actionValue) ||
                !root.TryGetProperty("title", out var titleValue)) return false;
            var action = actionValue.GetString();
            var title = titleValue.GetString()?.Trim();
            if (action is not ("prepare_purchase" or "create_task") || string.IsNullOrWhiteSpace(title) || title.Length > 200) return false;
            string? description = null;
            if (root.TryGetProperty("description", out var descriptionValue) && descriptionValue.ValueKind != JsonValueKind.Null)
            {
                description = descriptionValue.GetString();
                if (description?.Length > 4000) return false;
            }
            decimal? amount = null;
            if (root.TryGetProperty("amount", out var amountValue) && amountValue.ValueKind != JsonValueKind.Null)
            {
                if (!amountValue.TryGetDecimal(out var parsed) || parsed < 0) return false;
                amount = parsed;
            }
            int? quantity = null;
            if (root.TryGetProperty("quantity", out var quantityValue) && quantityValue.ValueKind != JsonValueKind.Null)
            {
                if (!quantityValue.TryGetInt32(out var parsed) || parsed < 0) return false;
                quantity = parsed;
            }
            if (action == "prepare_purchase" && quantity is null && amount is null) return false;
            plan = new AiActionPlan(action, title, description, amount, quantity);
            return true;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException) { return false; }
    }
}
