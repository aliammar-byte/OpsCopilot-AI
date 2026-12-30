using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OpsCopilot.Application;
using OpsCopilot.Domain;
using OpsCopilot.Infrastructure;
using Quartz;

namespace OpsCopilot.Api;

public sealed record WorkflowInstruction(string Instruction);

public static class WorkflowEndpoints
{
    public static void MapWorkflowEndpoints(this RouteGroupBuilder api)
    {
        var routes = api.MapGroup("/workflows").RequireAuthorization(policy => policy.RequireRole("admin", "manager"));
        routes.MapGet("/", async (ClaimsPrincipal user, OpsDbContext db, CancellationToken ct) =>
        {
            var workspace = Guid.Parse(user.FindFirstValue("workspace")!);
            return Results.Ok(await db.Workflows.AsNoTracking().Where(x => x.WorkspaceId == workspace).OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Take(100).ToListAsync(ct));
        });
        routes.MapPost("/generate", async (WorkflowInstruction input, ClaimsPrincipal user, OpsDbContext db, IChatProvider provider,
            AiQuotaService quota, WorkflowScheduler scheduler, ILogger<Program> logger, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(input.Instruction) || input.Instruction.Length > 2000) return Results.BadRequest(new { error = "Instruction must contain 1 to 2000 characters." });
            var workspace = Guid.Parse(user.FindFirstValue("workspace")!);
            var member = Guid.Parse(user.FindFirstValue(JwtRegisteredClaimNames.Sub)!);
            if (!await quota.ReserveAsync(workspace, false, ct)) return Results.StatusCode(429);
            var history = new Microsoft.SemanticKernel.ChatCompletion.ChatHistory();
            history.AddSystemMessage("Return only one flat JSON object. Every field must be a scalar; never nest fields or add fields. " +
                "Required fields: title string, trigger string, cron string or null, timeZone string, condition string, threshold integer, action string, maxRunsPerDay integer. " +
                "Allowed triggers: schedule, event. For schedule use a Quartz cron expression with seconds, e.g. 0 0 9 ? * MON. For event, cron must be null. " +
                "Allowed conditions: low_stock (threshold is units), overdue_approval (threshold is hours). " +
                "Allowed actions: prepare_purchase, create_task, notify. prepare_purchase requires low_stock. " +
                "For Monday at 9 AM UTC with stock below 10 and a purchase request, use this shape: " +
                "{\"title\":\"Monday stock review\",\"trigger\":\"schedule\",\"cron\":\"0 0 9 ? * MON\",\"timeZone\":\"UTC\",\"condition\":\"low_stock\",\"threshold\":10,\"action\":\"prepare_purchase\",\"maxRunsPerDay\":5}. " +
                "Use UTC unless the user specifies a valid time zone. The workflow is created disabled and reviewed by a human before enabling. " +
                "Never include code, SQL, URLs, credentials, or unsupported actions.");
            history.AddUserMessage(input.Instruction.Trim());
            ChatResult result;
            try { result = await provider.CompleteAsync(history, ct, ChatOutputFormat.WorkflowPlan); }
            catch (Exception error) when (AiProviderFailures.IsUnavailable(error, ct))
            {
                logger.LogWarning(error, "Workflow generation failed for workspace {WorkspaceId}", workspace);
                return Results.Problem("AI provider unavailable or rate limited.", statusCode: AiProviderFailures.StatusCode(error));
            }
            db.AiUsageEvents.Add(new AiUsageEvent
            {
                WorkspaceId = workspace,
                MemberId = member,
                Provider = result.Provider,
                Model = result.Model,
                InputTokens = result.InputTokens,
                OutputTokens = result.OutputTokens
            });
            if (!WorkflowPlan.TryParse(result.Content, out var plan) || !ValidSchedule(plan!))
            {
                await db.SaveChangesAsync(ct);
                return Results.UnprocessableEntity(new { error = "Generated workflow failed schema or schedule validation." });
            }
            var workflow = ToWorkflow(plan!, workspace, member);
            db.Workflows.Add(workflow);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/workflows/{workflow.Id}", workflow);
        });
        routes.MapPost("/", async (JsonElement input, ClaimsPrincipal user, OpsDbContext db, CancellationToken ct) =>
        {
            if (!WorkflowPlan.TryParse(input.GetRawText(), out var plan) || !ValidSchedule(plan!)) return Results.BadRequest(new { error = "Invalid workflow." });
            var workspace = Guid.Parse(user.FindFirstValue("workspace")!);
            var member = Guid.Parse(user.FindFirstValue(JwtRegisteredClaimNames.Sub)!);
            var workflow = ToWorkflow(plan!, workspace, member);
            db.Workflows.Add(workflow); await db.SaveChangesAsync(ct);
            return Results.Created($"/api/workflows/{workflow.Id}", workflow);
        });
        routes.MapPatch("/{id:guid}", async (Guid id, JsonElement input, ClaimsPrincipal user, OpsDbContext db, CancellationToken ct) =>
        {
            if (!WorkflowPlan.TryParse(input.GetRawText(), out var plan) || !ValidSchedule(plan!))
                return Results.BadRequest(new { error = "Invalid workflow." });
            var workspace = Guid.Parse(user.FindFirstValue("workspace")!);
            var workflow = await db.Workflows.SingleOrDefaultAsync(x => x.Id == id && x.WorkspaceId == workspace, ct);
            if (workflow is null) return Results.NotFound();
            if (workflow.Enabled) return Results.Conflict(new { error = "Disable the workflow before editing it." });
            workflow.Title = plan!.Title; workflow.Trigger = plan.Trigger; workflow.Cron = plan.Cron;
            workflow.TimeZone = plan.TimeZone; workflow.Condition = plan.Condition;
            workflow.Threshold = plan.Threshold; workflow.Action = plan.Action;
            workflow.MaxRunsPerDay = plan.MaxRunsPerDay;
            await db.SaveChangesAsync(ct);
            return Results.Ok(workflow);
        });
        routes.MapPost("/{id:guid}/enabled", async (Guid id, bool enabled, ClaimsPrincipal user, OpsDbContext db, WorkflowScheduler scheduler, CancellationToken ct) =>
        {
            var workspace = Guid.Parse(user.FindFirstValue("workspace")!);
            var workflow = await db.Workflows.SingleOrDefaultAsync(x => x.Id == id && x.WorkspaceId == workspace, ct);
            if (workflow is null) return Results.NotFound();
            workflow.Enabled = enabled;
            await scheduler.SyncAsync(workflow, ct);
            await db.SaveChangesAsync(ct);
            return Results.Ok(workflow);
        });
        routes.MapPost("/{id:guid}/run", async (Guid id, ClaimsPrincipal user, OpsDbContext db, WorkflowRunner runner, CancellationToken ct) =>
        {
            var workspace = Guid.Parse(user.FindFirstValue("workspace")!);
            if (!await db.Workflows.AnyAsync(x => x.Id == id && x.WorkspaceId == workspace, ct)) return Results.NotFound();
            var execution = await runner.RunAsync(id, "manual:" + Guid.NewGuid().ToString("N"), ct);
            return Results.Ok(execution);
        });
        routes.MapGet("/{id:guid}/executions", async (Guid id, ClaimsPrincipal user, OpsDbContext db, CancellationToken ct) =>
        {
            var workspace = Guid.Parse(user.FindFirstValue("workspace")!);
            if (!await db.Workflows.AnyAsync(x => x.Id == id && x.WorkspaceId == workspace, ct)) return Results.NotFound();
            return Results.Ok(await db.WorkflowExecutions.AsNoTracking().Where(x => x.WorkflowId == id && x.WorkspaceId == workspace)
                .OrderByDescending(x => x.StartedAt).ThenByDescending(x => x.Id).Take(100).ToListAsync(ct));
        });
    }

    private static Workflow ToWorkflow(WorkflowPlan plan, Guid workspace, Guid member) => new()
    {
        WorkspaceId = workspace,
        CreatedBy = member,
        Title = plan.Title,
        Trigger = plan.Trigger,
        Cron = plan.Cron,
        TimeZone = plan.TimeZone,
        Condition = plan.Condition,
        Threshold = plan.Threshold,
        Action = plan.Action,
        MaxRunsPerDay = plan.MaxRunsPerDay
    };

    private static bool ValidSchedule(WorkflowPlan plan)
    {
        try
        {
            _ = TimeZoneInfo.FindSystemTimeZoneById(plan.TimeZone);
            return plan.Trigger != "schedule" || CronExpression.TryParse(plan.Cron!, out _);
        }
        catch (TimeZoneNotFoundException) { return false; }
        catch (InvalidTimeZoneException) { return false; }
    }
}
