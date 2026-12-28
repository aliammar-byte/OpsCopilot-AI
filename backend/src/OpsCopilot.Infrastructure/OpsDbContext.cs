using Microsoft.EntityFrameworkCore;
using OpsCopilot.Domain;

namespace OpsCopilot.Infrastructure;

public sealed class OpsDbContext(DbContextOptions<OpsDbContext> options) : DbContext(options)
{
    public DbSet<Workspace> Workspaces => Set<Workspace>();
    public DbSet<Member> Members => Set<Member>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<OperationalRecord> Records => Set<OperationalRecord>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<ConversationMessage> ConversationMessages => Set<ConversationMessage>();
    public DbSet<AiUsageEvent> AiUsageEvents => Set<AiUsageEvent>();
    public DbSet<AiDailyQuota> AiDailyQuotas => Set<AiDailyQuota>();
    public DbSet<AiActionProposal> AiActionProposals => Set<AiActionProposal>();
    public DbSet<StoredDocument> Documents => Set<StoredDocument>();
    public DbSet<DocumentChunk> DocumentChunks => Set<DocumentChunk>();
    public DbSet<Workflow> Workflows => Set<Workflow>();
    public DbSet<WorkflowExecution> WorkflowExecutions => Set<WorkflowExecution>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<InventoryMovement> InventoryMovements => Set<InventoryMovement>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.Entity<Workspace>().Property(x => x.Name).HasMaxLength(160);
        builder.Entity<Workspace>().HasIndex(x => new { x.IsDemo, x.ExpiresAt });
        builder.Entity<Member>().HasIndex(x => x.Email).IsUnique();
        builder.Entity<Member>().Property(x => x.Email).HasMaxLength(320);
        builder.Entity<Member>().Property(x => x.Role).HasMaxLength(32);
        builder.Entity<RefreshToken>().HasIndex(x => x.Hash).IsUnique();
        builder.Entity<RefreshToken>().HasIndex(x => new { x.MemberId, x.ExpiresAt });
        builder.Entity<RefreshToken>().Property(x => x.Hash).HasMaxLength(64);
        builder.Entity<RefreshToken>().Property(x => x.ReplacedByHash).HasMaxLength(64);
        builder.Entity<OperationalRecord>().HasIndex(x => new { x.WorkspaceId, x.Kind, x.CreatedAt });
        builder.Entity<OperationalRecord>().ToTable("Records", table => table.HasCheckConstraint("CK_Records_Kind",
            "[Kind] IN ('department','employee','leave','product','supplier','purchase','expense','task','policy','document')"))
            .HasDiscriminator(x => x.Kind)
            .HasValue<DepartmentRecord>("department").HasValue<EmployeeRecord>("employee")
            .HasValue<LeaveRecord>("leave").HasValue<ProductRecord>("product")
            .HasValue<SupplierRecord>("supplier").HasValue<PurchaseRecord>("purchase")
            .HasValue<ExpenseRecord>("expense").HasValue<TaskRecord>("task")
            .HasValue<PolicyRecord>("policy").HasValue<DocumentRecord>("document");
        builder.Entity<OperationalRecord>().HasIndex(x => new { x.WorkspaceId, x.Kind, x.RelatedRecordId });
        builder.Entity<OperationalRecord>().HasAlternateKey(x => new { x.WorkspaceId, x.Id });
        builder.Entity<OperationalRecord>().HasOne<OperationalRecord>().WithMany()
            .HasForeignKey(x => new { x.WorkspaceId, x.RelatedRecordId })
            .HasPrincipalKey(x => new { x.WorkspaceId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<OperationalRecord>().Property(x => x.Amount).HasPrecision(18, 2);
        builder.Entity<OperationalRecord>().Property(x => x.Kind).HasMaxLength(40);
        builder.Entity<OperationalRecord>().Property(x => x.Status).HasMaxLength(40);
        builder.Entity<OperationalRecord>().Property(x => x.Title).HasMaxLength(200);
        builder.Entity<OperationalRecord>().Property(x => x.Code).HasMaxLength(64);
        builder.Entity<OperationalRecord>().Property(x => x.ContactEmail).HasMaxLength(320);
        builder.Entity<OperationalRecord>().HasIndex(x => new { x.WorkspaceId, x.Kind, x.Code }).IsUnique().HasFilter("[Code] IS NOT NULL");
        builder.Entity<DepartmentRecord>().Property(x => x.CostCenter).HasMaxLength(64);
        builder.Entity<EmployeeRecord>().Property(x => x.JobTitle).HasMaxLength(120);
        builder.Entity<LeaveRecord>().Property(x => x.Reason).HasMaxLength(1000);
        builder.Entity<ProductRecord>().Property(x => x.Unit).HasMaxLength(32);
        builder.Entity<SupplierRecord>().Property(x => x.Phone).HasMaxLength(32);
        builder.Entity<ExpenseRecord>().Property(x => x.Category).HasMaxLength(80);
        builder.Entity<TaskRecord>().Property(x => x.Priority).HasMaxLength(16);
        builder.Entity<AuditEvent>().HasIndex(x => new { x.WorkspaceId, x.CreatedAt });
        builder.Entity<Conversation>().HasIndex(x => new { x.WorkspaceId, x.MemberId, x.CreatedAt });
        builder.Entity<Conversation>().Property(x => x.Title).HasMaxLength(160);
        builder.Entity<ConversationMessage>().HasIndex(x => new { x.WorkspaceId, x.ConversationId, x.CreatedAt });
        builder.Entity<ConversationMessage>().Property(x => x.Role).HasMaxLength(16);
        builder.Entity<ConversationMessage>().Property(x => x.Content).HasMaxLength(12000);
        builder.Entity<AiUsageEvent>().HasIndex(x => new { x.WorkspaceId, x.CreatedAt });
        builder.Entity<AiDailyQuota>().HasIndex(x => new { x.WorkspaceId, x.Day }).IsUnique();
        builder.Entity<AiUsageEvent>().Property(x => x.Provider).HasMaxLength(32);
        builder.Entity<AiUsageEvent>().Property(x => x.Model).HasMaxLength(160);
        builder.Entity<AiActionProposal>().HasIndex(x => new { x.WorkspaceId, x.MemberId, x.CreatedAt });
        builder.Entity<AiActionProposal>().Property(x => x.Action).HasMaxLength(40);
        builder.Entity<AiActionProposal>().Property(x => x.Title).HasMaxLength(200);
        builder.Entity<AiActionProposal>().Property(x => x.Description).HasMaxLength(4000);
        builder.Entity<AiActionProposal>().Property(x => x.Amount).HasPrecision(18, 2);
        builder.Entity<AiActionProposal>().Property(x => x.Status).HasMaxLength(32);
        builder.Entity<StoredDocument>().HasIndex(x => new { x.WorkspaceId, x.CreatedAt });
        builder.Entity<StoredDocument>().Property(x => x.FileName).HasMaxLength(255);
        builder.Entity<StoredDocument>().Property(x => x.MediaType).HasMaxLength(100);
        builder.Entity<DocumentChunk>().HasIndex(x => new { x.WorkspaceId, x.DocumentId, x.Ordinal }).IsUnique();
        builder.Entity<DocumentChunk>().Property(x => x.Text).HasMaxLength(2000);
        builder.Entity<Workflow>().HasIndex(x => new { x.WorkspaceId, x.Enabled });
        builder.Entity<Workflow>().Property(x => x.Title).HasMaxLength(160);
        builder.Entity<Workflow>().Property(x => x.Trigger).HasMaxLength(20);
        builder.Entity<Workflow>().Property(x => x.Condition).HasMaxLength(40);
        builder.Entity<Workflow>().Property(x => x.Action).HasMaxLength(40);
        builder.Entity<Workflow>().Property(x => x.Cron).HasMaxLength(100);
        builder.Entity<Workflow>().Property(x => x.TimeZone).HasMaxLength(100);
        builder.Entity<WorkflowExecution>().HasIndex(x => new { x.WorkflowId, x.RunKey }).IsUnique();
        builder.Entity<WorkflowExecution>().HasIndex(x => new { x.WorkspaceId, x.StartedAt });
        builder.Entity<WorkflowExecution>().Property(x => x.RunKey).HasMaxLength(160);
        builder.Entity<WorkflowExecution>().Property(x => x.Status).HasMaxLength(32);
        builder.Entity<WorkflowExecution>().Property(x => x.Error).HasMaxLength(500);
        builder.Entity<Notification>().HasIndex(x => new { x.WorkspaceId, x.MemberId, x.Read, x.CreatedAt });
        builder.Entity<Notification>().Property(x => x.Title).HasMaxLength(160);
        builder.Entity<Notification>().Property(x => x.Body).HasMaxLength(1000);
        builder.Entity<Notification>().HasIndex(x => new { x.WorkspaceId, x.MemberId, x.AlertKey }).IsUnique();
        builder.Entity<Notification>().Property(x => x.AlertKey).HasMaxLength(160);
        builder.Entity<InventoryMovement>().HasIndex(x => new { x.WorkspaceId, x.ProductId, x.CreatedAt });
        builder.Entity<InventoryMovement>().Property(x => x.Reason).HasMaxLength(40);
    }
}
