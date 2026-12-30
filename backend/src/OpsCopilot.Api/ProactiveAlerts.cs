using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using OpsCopilot.Domain;
using OpsCopilot.Infrastructure;

namespace OpsCopilot.Api;

public sealed class ProactiveAlerts(OpsDbContext db, IHubContext<NotificationHub> hub, ILogger<ProactiveAlerts> logger)
{
    public async Task<int> ScanWorkspaceAsync(Guid workspace, CancellationToken ct)
    {
        var members = await db.Members.AsNoTracking().Where(x => x.WorkspaceId == workspace && x.IsActive && (x.Role == "admin" || x.Role == "manager"))
            .Select(x => x.Id).ToListAsync(ct);
        if (members.Count == 0) return 0;
        var low = await db.Records.AsNoTracking().Where(x => x.WorkspaceId == workspace && x.Kind == "product" && x.Quantity <= (x.ReorderLevel ?? 10))
            .OrderBy(x => x.Id).Select(x => new { x.Id, x.Title, x.Quantity }).Take(100).ToListAsync(ct);
        var cutoff = DateTime.UtcNow.AddHours(-48);
        var overdue = await db.Records.AsNoTracking().Where(x => x.WorkspaceId == workspace && x.Status == "pending" && x.CreatedAt < cutoff)
            .OrderBy(x => x.Id).Select(x => new { x.Id, x.Title }).Take(100).ToListAsync(ct);
        var existing = await db.Notifications.AsNoTracking().Where(x => x.WorkspaceId == workspace && x.AlertKey != null)
            .Select(x => new { x.MemberId, x.AlertKey }).ToListAsync(ct);
        var known = existing.Select(x => (x.MemberId, x.AlertKey)).ToHashSet();
        var created = new List<Notification>();
        foreach (var member in members)
        {
            foreach (var item in low)
            {
                var key = $"lowstock:{item.Id}";
                if (known.Contains((member, key))) continue;
                created.Add(new Notification
                {
                    WorkspaceId = workspace,
                    MemberId = member,
                    Title = "Low inventory",
                    Body = $"{item.Title} has {item.Quantity ?? 0} units remaining.",
                    AlertKey = key
                });
            }
            foreach (var item in overdue)
            {
                var key = $"overdue:{item.Id}";
                if (known.Contains((member, key))) continue;
                created.Add(new Notification
                {
                    WorkspaceId = workspace,
                    MemberId = member,
                    Title = "Overdue approval",
                    Body = $"{item.Title} has been pending for more than 48 hours.",
                    AlertKey = key
                });
            }
            if (overdue.Count >= 10 && !known.Contains((member, "bottleneck:approvals")))
                created.Add(new Notification
                {
                    WorkspaceId = workspace,
                    MemberId = member,
                    Title = "Approval bottleneck",
                    Body = $"{overdue.Count} requests have been pending for more than 48 hours.",
                    AlertKey = "bottleneck:approvals"
                });
        }
        if (created.Count == 0) return 0;
        db.Notifications.AddRange(created);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException error)
        {
            logger.LogWarning(error, "Concurrent alert scan for workspace {WorkspaceId}", workspace);
            db.ChangeTracker.Clear();
            return 0;
        }
        foreach (var item in created)
        {
            try { await hub.Clients.Group($"member:{workspace}:{item.MemberId}").SendAsync("notification", new { item.Id, item.Title, item.Body }, ct); }
            catch (Exception error) { logger.LogWarning(error, "Alert delivery failed for {NotificationId}", item.Id); }
        }
        return created.Count;
    }
}

public sealed class ProactiveAlertWorker(IServiceScopeFactory scopes, ILogger<ProactiveAlertWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(15));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<OpsDbContext>();
                var service = scope.ServiceProvider.GetRequiredService<ProactiveAlerts>();
                var workspaces = await db.Workspaces.AsNoTracking().OrderBy(x => x.Id).Select(x => x.Id).Take(1000).ToListAsync(stoppingToken);
                foreach (var workspace in workspaces) await service.ScanWorkspaceAsync(workspace, stoppingToken);
            }
            catch (Exception error) when (error is not OperationCanceledException) { logger.LogError(error, "Proactive alert scan failed"); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
