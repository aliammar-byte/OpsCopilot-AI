namespace OpsCopilot.Domain;

public sealed class Workspace
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Name { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public bool IsDemo { get; set; }
    public DateTime? ExpiresAt { get; set; }
}

public sealed class Member
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkspaceId { get; set; }
    public required string Email { get; set; }
    public required string Name { get; set; }
    public required string PasswordHash { get; set; }
    public required string Role { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class RefreshToken
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid MemberId { get; set; }
    public Guid WorkspaceId { get; set; }
    public required string Hash { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public string? ReplacedByHash { get; set; }
}

[System.Text.Json.Serialization.JsonDerivedType(typeof(DepartmentRecord))]
[System.Text.Json.Serialization.JsonDerivedType(typeof(EmployeeRecord))]
[System.Text.Json.Serialization.JsonDerivedType(typeof(LeaveRecord))]
[System.Text.Json.Serialization.JsonDerivedType(typeof(ProductRecord))]
[System.Text.Json.Serialization.JsonDerivedType(typeof(SupplierRecord))]
[System.Text.Json.Serialization.JsonDerivedType(typeof(PurchaseRecord))]
[System.Text.Json.Serialization.JsonDerivedType(typeof(ExpenseRecord))]
[System.Text.Json.Serialization.JsonDerivedType(typeof(TaskRecord))]
[System.Text.Json.Serialization.JsonDerivedType(typeof(PolicyRecord))]
[System.Text.Json.Serialization.JsonDerivedType(typeof(DocumentRecord))]
public abstract class OperationalRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkspaceId { get; set; }
    public string Kind { get; protected set; } = "";
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public string Status { get; set; } = "open";
    public decimal? Amount { get; set; }
    public int? Quantity { get; set; }
    public Guid? RelatedRecordId { get; set; }
    public string? Code { get; set; }
    public string? ContactEmail { get; set; }
    public DateOnly? StartOn { get; set; }
    public DateOnly? EndOn { get; set; }
    public DateOnly? DueOn { get; set; }
    public DateOnly? OccurredOn { get; set; }
    public int? ReorderLevel { get; set; }
    public Guid? OwnerId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class DepartmentRecord : OperationalRecord { public DepartmentRecord() => Kind = "department"; public string? CostCenter { get; set; } }
public sealed class EmployeeRecord : OperationalRecord { public EmployeeRecord() => Kind = "employee"; public string? JobTitle { get; set; } }
public sealed class LeaveRecord : OperationalRecord { public LeaveRecord() => Kind = "leave"; public string? Reason { get; set; } }
public sealed class ProductRecord : OperationalRecord { public ProductRecord() => Kind = "product"; public string? Unit { get; set; } }
public sealed class SupplierRecord : OperationalRecord { public SupplierRecord() => Kind = "supplier"; public string? Phone { get; set; } }
public sealed class PurchaseRecord : OperationalRecord { public PurchaseRecord() => Kind = "purchase"; public DateOnly? NeededOn { get; set; } }
public sealed class ExpenseRecord : OperationalRecord { public ExpenseRecord() => Kind = "expense"; public string? Category { get; set; } }
public sealed class TaskRecord : OperationalRecord { public TaskRecord() => Kind = "task"; public string? Priority { get; set; } }
public sealed class PolicyRecord : OperationalRecord { public PolicyRecord() => Kind = "policy"; }
public sealed class DocumentRecord : OperationalRecord { public DocumentRecord() => Kind = "document"; }

public static class OperationalRecordFactory
{
    public static OperationalRecord Create(string kind) => kind.ToLowerInvariant() switch
    {
        "department" => new DepartmentRecord(),
        "employee" => new EmployeeRecord(),
        "leave" => new LeaveRecord(),
        "product" => new ProductRecord(),
        "supplier" => new SupplierRecord(),
        "purchase" => new PurchaseRecord(),
        "expense" => new ExpenseRecord(),
        "task" => new TaskRecord(),
        "policy" => new PolicyRecord(),
        "document" => new DocumentRecord(),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}

public sealed class AuditEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkspaceId { get; set; }
    public Guid ActorId { get; set; }
    public required string Action { get; set; }
    public Guid? RecordId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class Conversation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkspaceId { get; set; }
    public Guid MemberId { get; set; }
    public string Title { get; set; } = "New conversation";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class ConversationMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ConversationId { get; set; }
    public Guid WorkspaceId { get; set; }
    public required string Role { get; set; }
    public required string Content { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class AiUsageEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkspaceId { get; set; }
    public Guid MemberId { get; set; }
    public required string Provider { get; set; }
    public required string Model { get; set; }
    public int InputTokens { get; set; }
    public int OutputTokens { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class AiDailyQuota
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkspaceId { get; set; }
    public DateOnly Day { get; set; }
    public int ReservedRequests { get; set; }
}

public sealed class AiActionProposal
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkspaceId { get; set; }
    public Guid MemberId { get; set; }
    public required string Action { get; set; }
    public required string Title { get; set; }
    public string? Description { get; set; }
    public decimal? Amount { get; set; }
    public int? Quantity { get; set; }
    public string Status { get; set; } = "proposed";
    public Guid? CreatedRecordId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class StoredDocument
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkspaceId { get; set; }
    public Guid UploadedBy { get; set; }
    public required string FileName { get; set; }
    public required string MediaType { get; set; }
    public required byte[] Content { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class DocumentChunk
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkspaceId { get; set; }
    public Guid DocumentId { get; set; }
    public int Ordinal { get; set; }
    public required string Text { get; set; }
}

public sealed class Workflow
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkspaceId { get; set; }
    public Guid CreatedBy { get; set; }
    public required string Title { get; set; }
    public required string Trigger { get; set; }
    public string? Cron { get; set; }
    public string TimeZone { get; set; } = "UTC";
    public required string Condition { get; set; }
    public int Threshold { get; set; }
    public required string Action { get; set; }
    public bool Enabled { get; set; }
    public int MaxRunsPerDay { get; set; } = 5;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class WorkflowExecution
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkspaceId { get; set; }
    public Guid WorkflowId { get; set; }
    public required string RunKey { get; set; }
    public string Status { get; set; } = "running";
    public int Attempts { get; set; } = 1;
    public string? Error { get; set; }
    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
    public DateTime? NextAttemptAt { get; set; }
}

public sealed class Notification
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkspaceId { get; set; }
    public Guid MemberId { get; set; }
    public required string Title { get; set; }
    public required string Body { get; set; }
    public bool Read { get; set; }
    public string? AlertKey { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class InventoryMovement
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkspaceId { get; set; }
    public Guid ProductId { get; set; }
    public Guid ActorId { get; set; }
    public int Delta { get; set; }
    public required string Reason { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
