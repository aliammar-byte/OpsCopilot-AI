namespace OpsCopilot.Application;

public static class RecordKinds
{
    public sealed record ValidationIssue(string Field, string Message);
    public static readonly HashSet<string> Allowed = new(StringComparer.OrdinalIgnoreCase)
    {
        "department", "employee", "leave", "product", "supplier", "purchase", "expense", "task", "document", "policy"
    };

    public static bool RequiresApproval(string kind) => kind is "leave" or "purchase" or "expense";

    public static bool CanCreate(string kind, string role) => role is "admin" or "manager" ||
        (role == "member" && kind is "leave" or "purchase" or "expense" or "task") ||
        role == "demo" && kind == "task";

    public static ValidationIssue? ValidateFields(string kind, string title, string? description, decimal? amount, int? quantity)
    {
        if (string.IsNullOrWhiteSpace(title) || title.Length > 200)
            return new("title", "Title is required and must be at most 200 characters.");
        if (description?.Length > 4000) return new("description", "Description must be at most 4000 characters.");
        if (amount < 0) return new("amount", "Amount cannot be negative.");
        if (amount is not null && (amount > 9999999999999999.99m || decimal.Round(amount.Value, 2) != amount))
            return new("amount", "Amount must fit 16 integer digits and at most two decimal places.");
        if (quantity < 0) return new("quantity", "Quantity cannot be negative.");
        if (amount is not null && kind is not ("expense" or "purchase" or "product"))
            return new("amount", "Amount is not valid for this module.");
        if (quantity is not null && kind is not ("product" or "purchase"))
            return new("quantity", "Quantity is not valid for this module.");
        return null;
    }

    public static string? RelatedKind(string kind) => kind switch
    {
        "employee" => "department",
        "product" => "supplier",
        "purchase" => "product",
        "leave" => "employee",
        _ => null
    };

    public static ValidationIssue? ValidateModuleFields(string kind, string? code, string? contactEmail,
        DateOnly? startOn, DateOnly? endOn, DateOnly? dueOn, DateOnly? occurredOn, int? reorderLevel)
    {
        if (code is not null && (kind is not ("department" or "supplier" or "product") || string.IsNullOrWhiteSpace(code) || code.Length > 64))
            return new("code", "Code is invalid for this module.");
        if (contactEmail is not null && (kind is not ("employee" or "supplier") ||
            contactEmail.Length > 320 || !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(contactEmail)))
            return new("contactEmail", "Contact email is invalid for this module.");
        if (startOn is not null || endOn is not null)
        {
            if (kind != "leave" || startOn is null || endOn is null || endOn < startOn || endOn.Value.DayNumber - startOn.Value.DayNumber > 365)
                return new(startOn is null ? "startOn" : "endOn", "Leave requires valid start and end dates, no more than 366 days apart.");
        }
        if (dueOn is not null && kind != "task") return new("dueOn", "Due date is valid only for tasks.");
        if (occurredOn is not null && kind != "expense") return new("occurredOn", "Expense date is valid only for expenses.");
        if (reorderLevel is not null && (kind != "product" || reorderLevel is < 0 or > 1000000))
            return new("reorderLevel", "Reorder level is invalid for this module.");
        return null;
    }

    public static bool CanSetStatus(string kind, string current, string requested) =>
        requested == current || (kind == "task" && requested is "open" or "in_progress" or "done");

    public static ValidationIssue? ValidateDetailFields(string kind, string? costCenter, string? jobTitle, string? reason,
        string? unit, string? phone, DateOnly? neededOn, string? category, string? priority)
    {
        if (costCenter is not null && (kind != "department" || costCenter.Length > 64)) return new("costCenter", "Cost center is invalid.");
        if (jobTitle is not null && (kind != "employee" || jobTitle.Length > 120)) return new("jobTitle", "Job title is invalid.");
        if (reason is not null && (kind != "leave" || reason.Length > 1000)) return new("reason", "Leave reason is invalid.");
        if (unit is not null && (kind != "product" || unit.Length > 32)) return new("unit", "Product unit is invalid.");
        if (phone is not null && (kind != "supplier" || !string.IsNullOrWhiteSpace(phone) && !System.Text.RegularExpressions.Regex.IsMatch(phone, @"^\+?[0-9 ()-]{7,32}$"))) return new("phone", "Supplier phone is invalid.");
        if (neededOn is not null && kind != "purchase") return new("neededOn", "Needed date is valid only for purchases.");
        if (category is not null && (kind != "expense" || category.Length > 80)) return new("category", "Expense category is invalid.");
        if (priority is not null && (kind != "task" || priority is not ("" or "low" or "normal" or "high"))) return new("priority", "Task priority is invalid.");
        return null;
    }
}

public interface IRecordDetailInput
{
    string? CostCenter { get; }
    string? JobTitle { get; }
    string? Reason { get; }
    string? Unit { get; }
    string? Phone { get; }
    DateOnly? NeededOn { get; }
    string? Category { get; }
    string? Priority { get; }
}

public sealed record CreateRecord(string Title, string? Description, decimal? Amount, int? Quantity, Guid? OwnerId,
    Guid? RelatedRecordId = null, string? Code = null, string? ContactEmail = null, DateOnly? StartOn = null,
    DateOnly? EndOn = null, DateOnly? DueOn = null, DateOnly? OccurredOn = null, int? ReorderLevel = null,
    string? CostCenter = null, string? JobTitle = null, string? Reason = null, string? Unit = null,
    string? Phone = null, DateOnly? NeededOn = null, string? Category = null, string? Priority = null) : IRecordDetailInput;
public sealed record UpdateRecord(string Title, string? Description, string Status, decimal? Amount, int? Quantity, Guid? OwnerId,
    Guid? RelatedRecordId = null, string? Code = null, string? ContactEmail = null, DateOnly? StartOn = null,
    DateOnly? EndOn = null, DateOnly? DueOn = null, DateOnly? OccurredOn = null, int? ReorderLevel = null,
    string? CostCenter = null, string? JobTitle = null, string? Reason = null, string? Unit = null,
    string? Phone = null, DateOnly? NeededOn = null, string? Category = null, string? Priority = null) : IRecordDetailInput;
public sealed record RegisterWorkspace(string WorkspaceName, string Name, string Email, string Password);
public sealed record Login(string Email, string Password);
