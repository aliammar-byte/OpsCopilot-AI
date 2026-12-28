using OpsCopilot.Domain;

namespace OpsCopilot.Application;

public abstract record RecordDetailsDto
{
    protected static string? Assign(string? incoming, string? current) => incoming is null ? current :
        string.IsNullOrWhiteSpace(incoming) ? null : incoming.Trim();

    public abstract void ApplyTo(OperationalRecord record);

    public static RecordDetailsDto From(string kind, IRecordDetailInput input) => kind.ToLowerInvariant() switch
    {
        "department" => new DepartmentDetailsDto(input.CostCenter),
        "employee" => new EmployeeDetailsDto(input.JobTitle),
        "leave" => new LeaveDetailsDto(input.Reason),
        "product" => new ProductDetailsDto(input.Unit),
        "supplier" => new SupplierDetailsDto(input.Phone),
        "purchase" => new PurchaseDetailsDto(input.NeededOn),
        "expense" => new ExpenseDetailsDto(input.Category),
        "task" => new TaskDetailsDto(input.Priority),
        "policy" or "document" => new EmptyDetailsDto(),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}

public sealed record DepartmentDetailsDto(string? CostCenter) : RecordDetailsDto
{
    public override void ApplyTo(OperationalRecord record) => ((DepartmentRecord)record).CostCenter = Assign(CostCenter, ((DepartmentRecord)record).CostCenter);
}

public sealed record EmployeeDetailsDto(string? JobTitle) : RecordDetailsDto
{
    public override void ApplyTo(OperationalRecord record) => ((EmployeeRecord)record).JobTitle = Assign(JobTitle, ((EmployeeRecord)record).JobTitle);
}

public sealed record LeaveDetailsDto(string? Reason) : RecordDetailsDto
{
    public override void ApplyTo(OperationalRecord record) => ((LeaveRecord)record).Reason = Assign(Reason, ((LeaveRecord)record).Reason);
}

public sealed record ProductDetailsDto(string? Unit) : RecordDetailsDto
{
    public override void ApplyTo(OperationalRecord record) => ((ProductRecord)record).Unit = Assign(Unit, ((ProductRecord)record).Unit);
}

public sealed record SupplierDetailsDto(string? Phone) : RecordDetailsDto
{
    public override void ApplyTo(OperationalRecord record) => ((SupplierRecord)record).Phone = Assign(Phone, ((SupplierRecord)record).Phone);
}

public sealed record PurchaseDetailsDto(DateOnly? NeededOn) : RecordDetailsDto
{
    public override void ApplyTo(OperationalRecord record) => ((PurchaseRecord)record).NeededOn = NeededOn ?? ((PurchaseRecord)record).NeededOn;
}

public sealed record ExpenseDetailsDto(string? Category) : RecordDetailsDto
{
    public override void ApplyTo(OperationalRecord record) => ((ExpenseRecord)record).Category = Assign(Category, ((ExpenseRecord)record).Category);
}

public sealed record TaskDetailsDto(string? Priority) : RecordDetailsDto
{
    public override void ApplyTo(OperationalRecord record) => ((TaskRecord)record).Priority = Assign(Priority, ((TaskRecord)record).Priority);
}

public sealed record EmptyDetailsDto : RecordDetailsDto
{
    public override void ApplyTo(OperationalRecord record) { }
}
