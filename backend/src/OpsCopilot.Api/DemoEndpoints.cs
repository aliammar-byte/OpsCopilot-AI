using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using OpsCopilot.Domain;
using OpsCopilot.Infrastructure;

namespace OpsCopilot.Api;

public static class DemoEndpoints
{
    public static void MapDemoEndpoints(this WebApplication app, string signingKey)
    {
        app.MapPost("/api/demo/start", async (OpsDbContext db, IPasswordHasher<Member> hasher, CancellationToken ct) =>
        {
            var workspace = new Workspace { Name = "Northstar Supply Co. (fictional demo)", IsDemo = true, ExpiresAt = DateTime.UtcNow.AddHours(1) };
            var member = new Member
            {
                WorkspaceId = workspace.Id,
                Name = "Demo Visitor",
                Email = $"demo-{workspace.Id:N}@example.invalid",
                Role = "demo",
                PasswordHash = ""
            };
            member.PasswordHash = hasher.HashPassword(member, Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)));
            var now = DateTime.UtcNow;
            var records = new OperationalRecord[]
            {
                New("department", "Operations", "Synthetic team handling daily logistics."),
                New("department", "Procurement", "Synthetic purchasing team."),
                New("employee", "Maya Chen", "Operations lead · fictional demo employee."),
                New("employee", "Elias Brooks", "Procurement manager · fictional demo employee."),
                New("employee", "Leila Hassan", "Finance analyst · fictional demo employee."),
                New("supplier", "Harbor Paper & Goods", "Fictional supplier; no external integration."),
                New("product", "A4 printer paper", "Synthetic inventory item.", quantity: 7),
                New("product", "Packing tape", "Synthetic inventory item.", quantity: 42),
                New("product", "Laptop chargers", "Synthetic inventory item.", quantity: 4),
                New("purchase", "Restock printer paper", "Synthetic request awaiting human approval.", status: "pending", amount: 240, quantity: 30),
                New("expense", "Courier service", "Synthetic expense record.", status: "approved", amount: 68),
                New("expense", "Conference travel", "Synthetic expense awaiting approval.", status: "pending", amount: 420),
                New("leave", "Annual leave · Maya Chen", "Synthetic request.", status: "pending"),
                New("task", "Review warehouse count", "Synthetic operational task.", status: "open"),
                New("task", "Prepare Q4 supplier review", "Synthetic operational task.", status: "done"),
                New("policy", "Travel policy", "Synthetic policy: train travel under 500 USD is permitted with manager approval.")
            };
            records[2].RelatedRecordId = records[0].Id;
            records[3].RelatedRecordId = records[1].Id;
            records[4].RelatedRecordId = records[0].Id;
            records[6].RelatedRecordId = records[5].Id;
            records[7].RelatedRecordId = records[5].Id;
            records[8].RelatedRecordId = records[5].Id;
            records[9].RelatedRecordId = records[6].Id;
            records[12].RelatedRecordId = records[2].Id;
            var workflow = new Workflow
            {
                WorkspaceId = workspace.Id,
                CreatedBy = member.Id,
                Title = "Monday stock review (sample history)",
                Trigger = "schedule",
                Cron = "0 0 9 ? * MON",
                Condition = "low_stock",
                Threshold = 10,
                Action = "prepare_purchase",
                Enabled = false
            };
            var execution = new WorkflowExecution
            {
                WorkspaceId = workspace.Id,
                WorkflowId = workflow.Id,
                RunKey = "demo:historical",
                Status = "succeeded",
                StartedAt = now.AddDays(-7),
                CompletedAt = now.AddDays(-7).AddSeconds(2)
            };
            db.Workspaces.Add(workspace); db.Members.Add(member); db.Records.AddRange(records); db.Workflows.Add(workflow); db.WorkflowExecutions.Add(execution);
            await db.SaveChangesAsync(ct);
            return Results.Ok(new
            {
                accessToken = AuthTokens.Access(member, signingKey, 60),
                member.Name,
                member.Role,
                member.WorkspaceId,
                workspaceName = workspace.Name,
                workspace.ExpiresAt
            });

            OperationalRecord New(string kind, string title, string description, string status = "open", decimal? amount = null, int? quantity = null)
            {
                var record = OperationalRecordFactory.Create(kind);
                record.WorkspaceId = workspace.Id; record.Title = title; record.Description = description;
                record.Status = status; record.Amount = amount; record.Quantity = quantity;
                record.CreatedAt = now.AddDays(-Random.Shared.Next(1, 28));
                return record;
            }
        }).RequireRateLimiting("demo");
    }
}

public sealed class DemoCleanupWorker(IServiceScopeFactory scopes, ILogger<DemoCleanupWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { await RunDueAsync(stoppingToken); }
            catch (Exception error) when (error is not OperationCanceledException) { logger.LogError(error, "Demo cleanup failed"); }
        }
    }

    public async Task RunDueAsync(CancellationToken stoppingToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OpsDbContext>();
        var expired = await db.Workspaces.AsNoTracking().Where(x => x.IsDemo && x.ExpiresAt < DateTime.UtcNow)
            .OrderBy(x => x.Id).Select(x => x.Id).Take(100).ToListAsync(stoppingToken);
        foreach (var id in expired)
        {
            await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var transaction = await db.Database.BeginTransactionAsync(stoppingToken);
                if (!await db.Workspaces.AnyAsync(x => x.Id == id && x.IsDemo && x.ExpiresAt < DateTime.UtcNow, stoppingToken)) return;
                await db.DocumentChunks.Where(x => x.WorkspaceId == id).ExecuteDeleteAsync(stoppingToken);
                await db.Documents.Where(x => x.WorkspaceId == id).ExecuteDeleteAsync(stoppingToken);
                await db.ConversationMessages.Where(x => x.WorkspaceId == id).ExecuteDeleteAsync(stoppingToken);
                await db.Conversations.Where(x => x.WorkspaceId == id).ExecuteDeleteAsync(stoppingToken);
                await db.AiUsageEvents.Where(x => x.WorkspaceId == id).ExecuteDeleteAsync(stoppingToken);
                await db.AiDailyQuotas.Where(x => x.WorkspaceId == id).ExecuteDeleteAsync(stoppingToken);
                await db.AiActionProposals.Where(x => x.WorkspaceId == id).ExecuteDeleteAsync(stoppingToken);
                await db.WorkflowExecutions.Where(x => x.WorkspaceId == id).ExecuteDeleteAsync(stoppingToken);
                await db.Workflows.Where(x => x.WorkspaceId == id).ExecuteDeleteAsync(stoppingToken);
                await db.InventoryMovements.Where(x => x.WorkspaceId == id).ExecuteDeleteAsync(stoppingToken);
                await db.Notifications.Where(x => x.WorkspaceId == id).ExecuteDeleteAsync(stoppingToken);
                await db.RefreshTokens.Where(x => x.WorkspaceId == id).ExecuteDeleteAsync(stoppingToken);
                await db.AuditEvents.Where(x => x.WorkspaceId == id).ExecuteDeleteAsync(stoppingToken);
                await db.Records.Where(x => x.WorkspaceId == id).ExecuteDeleteAsync(stoppingToken);
                await db.Members.Where(x => x.WorkspaceId == id).ExecuteDeleteAsync(stoppingToken);
                await db.Workspaces.Where(x => x.Id == id && x.IsDemo).ExecuteDeleteAsync(stoppingToken);
                await transaction.CommitAsync(stoppingToken);
            });
        }
    }
}
