using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using OpsCopilot.Domain;
using OpsCopilot.Infrastructure;

namespace OpsCopilot.Api;

[Authorize]
public sealed class NotificationHub : Hub
{
    public override async Task OnConnectedAsync()
    {
        var workspace = Context.User?.FindFirst("workspace")?.Value;
        var member = Context.User?.FindFirst(System.IdentityModel.Tokens.Jwt.JwtRegisteredClaimNames.Sub)?.Value;
        if (Guid.TryParse(workspace, out _) && Guid.TryParse(member, out _))
            await Groups.AddToGroupAsync(Context.ConnectionId, $"member:{workspace}:{member}");
        await base.OnConnectedAsync();
    }
}

public sealed class WorkflowRunner(OpsDbContext db, IHubContext<NotificationHub> hub, ILogger<WorkflowRunner> logger)
{
    public async Task<WorkflowExecution?> RunAsync(Guid workflowId, string runKey, CancellationToken ct)
    {
        if (runKey.Length > 160) throw new ArgumentOutOfRangeException(nameof(runKey));
        var workflow = await db.Workflows.AsNoTracking().SingleOrDefaultAsync(x => x.Id == workflowId, ct);
        if (workflow is null || (!workflow.Enabled && !runKey.StartsWith("manual:", StringComparison.Ordinal))) return null;
        var execution = await db.WorkflowExecutions.SingleOrDefaultAsync(x => x.WorkflowId == workflowId && x.RunKey == runKey, ct);
        if (execution is not null)
        {
            var now = DateTime.UtcNow;
            var staleBefore = now.AddMinutes(-15);
            var retryable = execution.Status == "failed" && execution.NextAttemptAt <= now ||
                execution.Status == "running" && execution.StartedAt <= staleBefore;
            if (!retryable || execution.Attempts >= 3) return execution;
            var claimed = await db.WorkflowExecutions.Where(x => x.Id == execution.Id && x.Status == execution.Status &&
                x.Attempts == execution.Attempts && (x.Status == "failed" && x.NextAttemptAt <= now ||
                x.Status == "running" && x.StartedAt <= staleBefore))
                .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.Status, "running").SetProperty(x => x.Attempts, x => x.Attempts + 1)
                    .SetProperty(x => x.StartedAt, now).SetProperty(x => x.NextAttemptAt, (DateTime?)null), ct);
            if (claimed == 0) return execution;
            db.Entry(execution).State = EntityState.Detached;
            execution = await db.WorkflowExecutions.SingleAsync(x => x.Id == execution.Id, ct);
        }
        else
        {
            execution = new WorkflowExecution { WorkspaceId = workflow.WorkspaceId, WorkflowId = workflow.Id, RunKey = runKey };
            db.WorkflowExecutions.Add(execution);
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException)
            {
                db.Entry(execution).State = EntityState.Detached;
                return await db.WorkflowExecutions.AsNoTracking().SingleOrDefaultAsync(x => x.WorkflowId == workflowId && x.RunKey == runKey, ct);
            }
        }
        try
        {
            var today = DateTime.UtcNow.Date;
            var runCount = await db.WorkflowExecutions.CountAsync(x => x.WorkflowId == workflowId && x.Status == "succeeded" && x.StartedAt >= today, ct);
            if (runCount >= workflow.MaxRunsPerDay)
            {
                execution.Status = "limited"; execution.CompletedAt = DateTime.UtcNow;
                await db.SaveChangesAsync(ct);
                return execution;
            }
            IQueryable<OperationalRecord> query = db.Records.Where(x => x.WorkspaceId == workflow.WorkspaceId);
            if (workflow.Condition == "low_stock") query = query.Where(x => x.Kind == "product" && x.Quantity < workflow.Threshold);
            else if (workflow.Condition == "overdue_approval")
            {
                var cutoff = DateTime.UtcNow.AddHours(-workflow.Threshold);
                query = query.Where(x => x.Status == "pending" && x.CreatedAt <= cutoff);
            }
            else throw new InvalidOperationException("Workflow condition is not allowed.");
            if (runKey.StartsWith("event:", StringComparison.Ordinal))
            {
                if (!Guid.TryParse(runKey.AsSpan("event:".Length), out var sourceId))
                    throw new InvalidOperationException("Event source is invalid.");
                query = query.Where(x => x.Id == sourceId);
            }
            var candidates = await query.AsNoTracking().OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).Take(20).ToListAsync(ct);
            var prefix = $"Workflow {workflow.Id}; source ";
            var targetKind = workflow.Action == "prepare_purchase" ? "purchase" : "task";
            var prior = workflow.Action == "notify" ? [] : await db.Records.AsNoTracking()
                .Where(x => x.WorkspaceId == workflow.WorkspaceId && x.Kind == targetKind && x.Description != null && x.Description.StartsWith(prefix) && x.Status != "rejected" && x.Status != "done")
                .Select(x => x.Description!).ToListAsync(ct);
            var recipients = await db.Members.AsNoTracking().Where(x => x.WorkspaceId == workflow.WorkspaceId && (x.Role == "admin" || x.Role == "manager"))
                .Select(x => x.Id).ToListAsync(ct);
            var notifications = new List<Notification>();
            var executionId = execution.Id;
            await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                notifications.Clear();
                execution = await db.WorkflowExecutions.SingleAsync(x => x.Id == executionId, ct);
                if (execution.Status == "succeeded") return;
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                foreach (var source in candidates)
                {
                    if (workflow.Action != "notify" && prior.Any(x => x == prefix + source.Id)) continue;
                    OperationalRecord? created = workflow.Action switch
                    {
                        "prepare_purchase" => new PurchaseRecord
                        {
                            WorkspaceId = workflow.WorkspaceId,
                            Title = "Restock: " + source.Title,
                            Description = prefix + source.Id,
                            Quantity = Math.Max(workflow.Threshold * 2 - (source.Quantity ?? 0), 1),
                            Status = "pending"
                        },
                        "create_task" => new TaskRecord
                        {
                            WorkspaceId = workflow.WorkspaceId,
                            Title = "Review: " + source.Title,
                            Description = prefix + source.Id
                        },
                        "notify" => null,
                        _ => throw new InvalidOperationException("Workflow action is not allowed.")
                    };
                    if (created is not null)
                    {
                        db.Records.Add(created);
                        db.AuditEvents.Add(new AuditEvent
                        {
                            WorkspaceId = workflow.WorkspaceId,
                            ActorId = workflow.CreatedBy,
                            Action = "workflow.record.created",
                            RecordId = created.Id
                        });
                    }
                    foreach (var recipient in recipients)
                        notifications.Add(new Notification
                        {
                            WorkspaceId = workflow.WorkspaceId,
                            MemberId = recipient,
                            AlertKey = $"workflow:{executionId}:{source.Id}:{recipient}",
                            Title = created is null ? "Operational alert" : "Workflow action prepared",
                            Body = created is null ? $"{source.Title} matched {workflow.Condition}." : $"{created.Title} was created by {workflow.Title}."
                        });
                }
                db.Notifications.AddRange(notifications);
                execution.Status = "succeeded"; execution.CompletedAt = DateTime.UtcNow; execution.Error = null;
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            });
            notifications = await db.Notifications.AsNoTracking()
                .Where(x => x.WorkspaceId == workflow.WorkspaceId && x.AlertKey != null && x.AlertKey.StartsWith($"workflow:{executionId}:"))
                .OrderBy(x => x.Id).ToListAsync(ct);
            foreach (var notification in notifications)
            {
                try { await hub.Clients.Group($"member:{workflow.WorkspaceId}:{notification.MemberId}").SendAsync("notification", new { notification.Id, notification.Title, notification.Body }, ct); }
                catch (Exception error) { logger.LogWarning(error, "Notification delivery failed for {NotificationId}", notification.Id); }
            }
            return execution;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogError(error, "Workflow {WorkflowId} run {RunKey} failed", workflowId, runKey);
            db.ChangeTracker.Clear();
            var failed = await db.WorkflowExecutions.SingleAsync(x => x.Id == execution.Id, ct);
            failed.Status = "failed"; failed.Error = error.GetType().Name; failed.CompletedAt = DateTime.UtcNow;
            failed.NextAttemptAt = failed.Attempts < 3 ? DateTime.UtcNow.AddMinutes(Math.Pow(2, failed.Attempts)) : null;
            await db.SaveChangesAsync(ct);
            return failed;
        }
    }

    public async Task HandleRecordCreatedAsync(Guid workspace, string kind, Guid recordId, CancellationToken ct)
    {
        var workflows = await db.Workflows.AsNoTracking().Where(x => x.WorkspaceId == workspace && x.Enabled && x.Trigger == "event" &&
            ((x.Condition == "low_stock" && kind == "product") || (x.Condition == "overdue_approval" && (kind == "purchase" || kind == "expense" || kind == "leave"))))
            .Select(x => x.Id).ToListAsync(ct);
        foreach (var id in workflows) await RunAsync(id, "event:" + recordId, ct);
    }
}

public sealed class WorkflowRetryService(IServiceScopeFactory scopes, ILogger<WorkflowRetryService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await RunDueAsync(stoppingToken);
            }
            catch (Exception error) when (error is not OperationCanceledException) { logger.LogError(error, "Workflow retry scan failed"); }
        }
    }

    public async Task RunDueAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OpsDbContext>();
        var now = DateTime.UtcNow;
        var staleBefore = now.AddMinutes(-15);
        var due = await db.WorkflowExecutions.AsNoTracking().Where(x => x.Attempts < 3 &&
            (x.Status == "failed" && x.NextAttemptAt <= now || x.Status == "running" && x.StartedAt <= staleBefore))
            .OrderBy(x => x.StartedAt).ThenBy(x => x.Id).Take(20).Select(x => new { x.WorkflowId, x.RunKey }).ToListAsync(ct);
        var runner = scope.ServiceProvider.GetRequiredService<WorkflowRunner>();
        foreach (var item in due) await runner.RunAsync(item.WorkflowId, item.RunKey, ct);
    }
}
