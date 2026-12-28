using Microsoft.EntityFrameworkCore;
using OpsCopilot.Domain;
using OpsCopilot.Infrastructure;
using Quartz;

namespace OpsCopilot.Api;

public sealed class WorkflowScheduler(ISchedulerFactory factory, IConfiguration configuration)
{
    public async Task SyncAsync(Workflow workflow, CancellationToken ct)
    {
        if (configuration["Scheduling:Mode"] == "external") return;
        var scheduler = await factory.GetScheduler(ct);
        var key = new JobKey(workflow.Id.ToString("N"), "workflows");
        await scheduler.DeleteJob(key, ct);
        if (!workflow.Enabled || workflow.Trigger != "schedule" || workflow.Cron is null) return;
        var zone = TimeZoneInfo.FindSystemTimeZoneById(workflow.TimeZone);
        var job = JobBuilder.Create<WorkflowJob>().WithIdentity(key).UsingJobData("workflowId", workflow.Id.ToString()).Build();
        var trigger = TriggerBuilder.Create().WithIdentity(workflow.Id.ToString("N"), "workflow-triggers")
            .WithCronSchedule(workflow.Cron, x => x.InTimeZone(zone).WithMisfireInstruction(CronTriggerMisfireInstruction.DoNothing)).Build();
        await scheduler.ScheduleJob(job, trigger, new ScheduleJobOptions(), ct);
    }
}

public sealed class WorkflowJob(WorkflowRunner runner) : IJob
{
    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        var id = Guid.Parse(context.MergedJobDataMap.GetString("workflowId")!);
        var fire = context.ScheduledFireTimeUtc ?? DateTimeOffset.UtcNow;
        await runner.RunAsync(id, "schedule:" + fire.UtcDateTime.ToString("yyyyMMddHHmmss"), cancellationToken);
    }
}

public sealed class WorkflowScheduleLoader(IServiceScopeFactory scopes, WorkflowScheduler scheduler) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OpsDbContext>();
        var workflows = await db.Workflows.AsNoTracking().Where(x => x.Enabled && x.Trigger == "schedule").ToListAsync(cancellationToken);
        foreach (var workflow in workflows) await scheduler.SyncAsync(workflow, cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
