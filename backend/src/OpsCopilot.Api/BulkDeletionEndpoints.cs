using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Data;
using Microsoft.EntityFrameworkCore;
using OpsCopilot.Application;
using OpsCopilot.Domain;
using OpsCopilot.Infrastructure;

namespace OpsCopilot.Api;

public static class BulkDeletionEndpoints
{
    public sealed record Confirmation(string Phrase, Guid OperationId);

    public static void MapBulkDeletion(this RouteGroupBuilder api)
    {
        api.MapPost("/records/{kind}/delete-all", async (string kind, Confirmation input, ClaimsPrincipal user,
            IServiceScopeFactory scopes, CancellationToken ct) =>
        {
            if (!RecordKinds.Allowed.Contains(kind)) return Results.NotFound();
            kind = kind.ToLowerInvariant();
            if (!user.IsInRole("admin")) return Results.Forbid();
            if (input.Phrase != $"DELETE {kind.ToUpperInvariant()}")
                return Results.BadRequest(new { error = $"Type DELETE {kind.ToUpperInvariant()} to confirm." });
            if (input.OperationId == Guid.Empty) return Results.BadRequest(new { error = "An operation ID is required." });
            var workspace = Guid.Parse(user.FindFirstValue("workspace")!);
            var actor = Guid.Parse(user.FindFirstValue(JwtRegisteredClaimNames.Sub)!);
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<OpsDbContext>();
            var result = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
                var previous = await db.AuditEvents.AsNoTracking().SingleOrDefaultAsync(x => x.Id == input.OperationId && x.WorkspaceId == workspace, ct);
                if (previous is not null) return previous.Action == $"records.{kind}.deleted_all" ? -2 : -3;
                var ids = db.Records.Where(x => x.WorkspaceId == workspace && x.Kind == kind).Select(x => x.Id);
                if (await db.Records.AnyAsync(x => x.WorkspaceId == workspace && x.RelatedRecordId != null && ids.Contains(x.RelatedRecordId.Value), ct))
                    return -1;
                if (RecordKinds.RequiresApproval(kind) && await db.Records.AnyAsync(x => x.WorkspaceId == workspace && x.Kind == kind && x.Status != "pending", ct)) return -4;
                if (kind == "product" && await db.InventoryMovements.AnyAsync(x => x.WorkspaceId == workspace && ids.Contains(x.ProductId), ct)) return -5;
                var deletedIds = await ids.ToListAsync(ct);
                var count = await db.Records.Where(x => x.WorkspaceId == workspace && x.Kind == kind).ExecuteDeleteAsync(ct);
                db.AuditEvents.AddRange(deletedIds.Select(id => new AuditEvent { WorkspaceId = workspace, ActorId = actor, Action = "record.deleted", RecordId = id }));
                db.AuditEvents.Add(new AuditEvent { Id = input.OperationId, WorkspaceId = workspace, ActorId = actor, Action = $"records.{kind}.deleted_all" });
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                return count;
            });
            return result switch
            {
                -1 => Results.Conflict(new { error = "Another module contains linked records. Delete those records first." }),
                -2 => Results.Ok(new { deleted = 0, alreadyCompleted = true }),
                -3 => Results.Conflict(new { error = "This operation ID was used for another action." }),
                -4 => Results.Conflict(new { error = "Decided requests cannot be deleted. Review them individually." }),
                -5 => Results.Conflict(new { error = "Products with inventory history cannot be deleted individually. Empty the workspace data to remove all operational history." }),
                _ => Results.Ok(new { deleted = result, alreadyCompleted = false })
            };
        });

        api.MapPost("/workspace/reset-data", async (Confirmation input, ClaimsPrincipal user,
            IServiceScopeFactory scopes, IVectorIndex vectors, ILogger<Program> logger, CancellationToken ct) =>
        {
            if (!user.IsInRole("admin")) return Results.Forbid();
            if (input.Phrase != "DELETE WORKSPACE DATA")
                return Results.BadRequest(new { error = "Type DELETE WORKSPACE DATA to confirm." });
            if (input.OperationId == Guid.Empty) return Results.BadRequest(new { error = "An operation ID is required." });
            var workspace = Guid.Parse(user.FindFirstValue("workspace")!);
            var actor = Guid.Parse(user.FindFirstValue(JwtRegisteredClaimNames.Sub)!);
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<OpsDbContext>();
            var count = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
                var previous = await db.AuditEvents.AsNoTracking().SingleOrDefaultAsync(x => x.Id == input.OperationId && x.WorkspaceId == workspace, ct);
                if (previous is not null) return previous.Action == "workspace.data.reset" ? -1 : -2;
                await db.DocumentChunks.Where(x => x.WorkspaceId == workspace).ExecuteDeleteAsync(ct);
                await db.Documents.Where(x => x.WorkspaceId == workspace).ExecuteDeleteAsync(ct);
                await db.ConversationMessages.Where(x => x.WorkspaceId == workspace).ExecuteDeleteAsync(ct);
                await db.Conversations.Where(x => x.WorkspaceId == workspace).ExecuteDeleteAsync(ct);
                await db.AiActionProposals.Where(x => x.WorkspaceId == workspace).ExecuteDeleteAsync(ct);
                await db.WorkflowExecutions.Where(x => x.WorkspaceId == workspace).ExecuteDeleteAsync(ct);
                await db.Workflows.Where(x => x.WorkspaceId == workspace).ExecuteDeleteAsync(ct);
                await db.InventoryMovements.Where(x => x.WorkspaceId == workspace).ExecuteDeleteAsync(ct);
                await db.Notifications.Where(x => x.WorkspaceId == workspace).ExecuteDeleteAsync(ct);
                // Relationships are restricted, so delete dependent records before their parents.
                await db.Records.Where(x => x.WorkspaceId == workspace && x.RelatedRecordId != null)
                    .ExecuteUpdateAsync(update => update.SetProperty(x => x.RelatedRecordId, (Guid?)null), ct);
                var count = 0;
                foreach (var kind in new[] { "purchase", "leave", "employee", "product", "expense", "task", "policy", "document", "supplier", "department" })
                    count += await db.Records.Where(x => x.WorkspaceId == workspace && x.Kind == kind).ExecuteDeleteAsync(ct);
                db.AuditEvents.Add(new AuditEvent { Id = input.OperationId, WorkspaceId = workspace, ActorId = actor, Action = "workspace.data.reset" });
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                return count;
            });
            if (count == -2) return Results.Conflict(new { error = "This operation ID was used for another action." });
            if (await db.Documents.AnyAsync(x => x.WorkspaceId == workspace, ct))
                return Results.Conflict(new { error = "New documents were uploaded during or after this reset. Their index was not cleared; retry with a new reset only after reviewing them." });
            try
            {
                // Qdrant is external to SQL; retrying this idempotent call finishes cleanup after a partial failure.
                await vectors.DeleteWorkspaceAsync(workspace, ct);
            }
            catch (Exception error) when (error is HttpRequestException or TaskCanceledException)
            {
                logger.LogError(error, "Vector cleanup failed after workspace data reset for {WorkspaceId}", workspace);
                return Results.Json(new
                {
                    deleted = Math.Max(count, 0),
                    alreadyCompleted = count == -1,
                    vectorIndexCleared = false,
                    warning = "SQL data was deleted, but the document index could not be cleared. Retry with the same operation ID."
                }, statusCode: 207);
            }
            return Results.Ok(new
            {
                deleted = Math.Max(count, 0),
                alreadyCompleted = count == -1,
                vectorIndexCleared = true,
                retained = "Workspace, members, audit history and AI usage limits"
            });
        });
    }
}
