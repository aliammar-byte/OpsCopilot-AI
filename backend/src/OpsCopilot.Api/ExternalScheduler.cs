using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using OpsCopilot.Infrastructure;
using Quartz;

namespace OpsCopilot.Api;

public static class ExternalScheduler
{
    public static void MapExternalScheduler(this WebApplication app)
    {
        if (app.Configuration["Scheduling:Mode"] != "external") return;
        var key = app.Configuration["Scheduler:Key"];
        if (string.IsNullOrWhiteSpace(key) || Encoding.UTF8.GetByteCount(key) < 32)
            throw new InvalidOperationException("Scheduler:Key must contain at least 32 bytes in external scheduling mode.");
        var expected = Encoding.UTF8.GetBytes(key);
        app.MapPost("/internal/scheduler/tick", async (HttpContext context, OpsDbContext db,
            WorkflowRunner runner, WorkflowRetryService retries, DemoCleanupWorker cleanup,
            ProactiveAlerts alerts, CancellationToken ct) =>
        {
            var supplied = context.Request.Headers["X-Ops-Scheduler-Key"].ToString();
            var bytes = Encoding.UTF8.GetBytes(supplied);
            if (bytes.Length != expected.Length || !CryptographicOperations.FixedTimeEquals(bytes, expected))
                return Results.Unauthorized();

            var now = DateTimeOffset.UtcNow;
            var workflows = await db.Workflows.AsNoTracking().Where(x => x.Enabled && x.Trigger == "schedule" && x.Cron != null)
                .OrderBy(x => x.Id).Take(500).ToListAsync(ct);
            var scheduled = 0;
            foreach (var workflow in workflows)
            {
                var last = await db.WorkflowExecutions.AsNoTracking().Where(x => x.WorkflowId == workflow.Id && x.RunKey.StartsWith("schedule:"))
                    .OrderByDescending(x => x.RunKey).Select(x => x.RunKey).FirstOrDefaultAsync(ct);
                var start = last is null
                    ? new DateTimeOffset(workflow.CreatedAt > now.UtcDateTime.AddDays(-7) ? workflow.CreatedAt : now.UtcDateTime.AddDays(-7), TimeSpan.Zero)
                    : new DateTimeOffset(DateTime.ParseExact(last[9..], "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal), TimeSpan.Zero);
                var cron = new CronExpression(workflow.Cron!, TimeZoneInfo.FindSystemTimeZoneById(workflow.TimeZone));
                for (var count = 0; count < 50; count++)
                {
                    var fire = cron.GetNextValidTimeAfter(start);
                    if (fire is null || fire > now) break;
                    await runner.RunAsync(workflow.Id, "schedule:" + fire.Value.UtcDateTime.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture), ct);
                    scheduled++;
                    start = fire.Value;
                }
            }
            await retries.RunDueAsync(ct);
            await cleanup.RunDueAsync(ct);
            var workspaces = await db.Workspaces.AsNoTracking().Where(x => !x.IsDemo)
                .OrderBy(x => x.Id).Take(100).Select(x => x.Id).ToListAsync(ct);
            foreach (var workspace in workspaces) await alerts.ScanWorkspaceAsync(workspace, ct);
            return Results.Ok(new { scheduled, workspaces = workspaces.Count });
        });
    }
}
