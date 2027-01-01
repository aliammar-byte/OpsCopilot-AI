using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OpsCopilot.Application;
using OpsCopilot.Domain;
using OpsCopilot.Infrastructure;

namespace OpsCopilot.Api;

public static class RecordCreation
{
    public static async Task<IResult> CreateAsync(string kind, CreateRecord input, ClaimsPrincipal user, OpsDbContext db,
        WorkflowRunner workflows, ILogger<Program> logger, CancellationToken ct, string? externalId = null)
    {
        if (!RecordKinds.Allowed.Contains(kind)) return Results.NotFound();
        var role = user.FindFirstValue(ClaimTypes.Role) ?? "";
        if (!RecordKinds.CanCreate(kind.ToLowerInvariant(), role)) return Results.Forbid();
        if (RecordKinds.ValidateFields(kind.ToLowerInvariant(), input.Title, input.Description, input.Amount, input.Quantity) is { } createError)
            return Results.ValidationProblem(new Dictionary<string, string[]> { [createError.Field] = [createError.Message] });
        if (RecordKinds.ValidateModuleFields(kind.ToLowerInvariant(), input.Code, input.ContactEmail, input.StartOn,
            input.EndOn, input.DueOn, input.OccurredOn, input.ReorderLevel) is { } moduleError)
            return Results.ValidationProblem(new Dictionary<string, string[]> { [moduleError.Field] = [moduleError.Message] });
        if (RecordKinds.ValidateDetailFields(kind.ToLowerInvariant(), input.CostCenter, input.JobTitle, input.Reason,
            input.Unit, input.Phone, input.NeededOn, input.Category, input.Priority) is { } detailError)
            return Results.ValidationProblem(new Dictionary<string, string[]> { [detailError.Field] = [detailError.Message] });
        var workspace = Guid.Parse(user.FindFirstValue("workspace")!);
        var actor = Guid.Parse(user.FindFirstValue(JwtRegisteredClaimNames.Sub)!);
        var fingerprint = "import." + Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(input)));
        var stableId = externalId is null ? Guid.NewGuid() : new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"{workspace}:{kind}:{externalId}"))[..16]);
        if (externalId is not null && await db.AuditEvents.AnyAsync(x => x.WorkspaceId == workspace && x.RecordId == stableId && x.Action == "record.deleted" &&
            !db.AuditEvents.Any(reset => reset.WorkspaceId == workspace && reset.Action == "workspace.data.reset" && reset.CreatedAt >= x.CreatedAt), ct))
            return Results.Conflict(new { error = "This source ID belonged to a deleted record. Choose a new source ID to import a new record." });
        if (externalId is not null && await db.Records.AsNoTracking().AnyAsync(x => x.Id == stableId && x.WorkspaceId == workspace, ct))
        {
            if (role is "member" or "demo" && !await db.Records.AnyAsync(x => x.Id == stableId && x.WorkspaceId == workspace && x.OwnerId == actor, ct)) return Results.Forbid();
            if (!await db.AuditEvents.AnyAsync(x => x.RecordId == stableId && x.WorkspaceId == workspace && x.Action == fingerprint &&
                !db.AuditEvents.Any(reset => reset.WorkspaceId == workspace && reset.Action == "workspace.data.reset" && reset.CreatedAt >= x.CreatedAt), ct))
                return Results.Conflict(new { error = "External ID already imported with different data. Use the normal edit operation to update it." });
            await workflows.HandleRecordCreatedAsync(workspace, kind, stableId, ct);
            return Results.Ok(new { id = stableId, duplicate = true });
        }
        var code = input.Code?.Trim().ToUpperInvariant();
        if (code is not null && await db.Records.AnyAsync(x => x.WorkspaceId == workspace && x.Kind == kind.ToLowerInvariant() && x.Code == code, ct))
            return Results.Conflict(new { errors = new { code = new[] { "Code already exists in this module." } } });
        if (input.OwnerId is Guid owner && !await db.Members.AnyAsync(x => x.Id == owner && x.WorkspaceId == workspace, ct))
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["ownerId"] = ["Owner must belong to this workspace."] });
        if (input.RelatedRecordId is Guid related &&
            (RecordKinds.RelatedKind(kind.ToLowerInvariant()) is not { } relatedKind ||
             !await db.Records.AnyAsync(x => x.Id == related && x.WorkspaceId == workspace && x.Kind == relatedKind, ct)))
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["relatedRecordId"] = ["Related record must belong to this workspace and module."] });
        var record = OperationalRecordFactory.Create(kind);
        record.Id = stableId;
        record.WorkspaceId = workspace; record.Title = input.Title.Trim(); record.Description = input.Description;
        record.Amount = input.Amount; record.Quantity = input.Quantity; record.RelatedRecordId = input.RelatedRecordId;
        record.Code = code; record.ContactEmail = input.ContactEmail?.Trim().ToLowerInvariant(); record.StartOn = input.StartOn;
        record.EndOn = input.EndOn; record.DueOn = input.DueOn; record.OccurredOn = input.OccurredOn; record.ReorderLevel = input.ReorderLevel;
        RecordDetailsDto.From(kind, input).ApplyTo(record);
        record.OwnerId = role is "demo" or "member" ? Guid.Parse(user.FindFirstValue(JwtRegisteredClaimNames.Sub)!) : input.OwnerId;
        record.Status = RecordKinds.RequiresApproval(kind.ToLowerInvariant()) ? "pending" : "open";
        db.Records.Add(record); db.AuditEvents.Add(new AuditEvent { WorkspaceId = workspace, ActorId = Guid.Parse(user.FindFirstValue(JwtRegisteredClaimNames.Sub)!), Action = "record.created", RecordId = record.Id });
        if (externalId is not null) db.AuditEvents.Add(new AuditEvent { WorkspaceId = workspace, ActorId = actor, Action = fingerprint, RecordId = record.Id });
        try { await db.SaveChangesAsync(ct); }
        catch (Exception error) when (externalId is not null && error is DbUpdateException or TimeoutException)
        {
            db.ChangeTracker.Clear();
            if (!await db.AuditEvents.AnyAsync(x => x.RecordId == stableId && x.WorkspaceId == workspace && x.Action == fingerprint, ct))
            {
                if (error.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 })
                    return Results.Conflict(new { error = "A concurrent import used this module code. Choose a unique code or reuse the original source ID." });
                throw;
            }
        }
        try { await workflows.HandleRecordCreatedAsync(workspace, record.Kind, record.Id, ct); }
        catch (Exception error) when (error is not OperationCanceledException) { logger.LogError(error, "Record created but event workflow dispatch failed for {RecordId}", record.Id); }
        return Results.Created($"/api/records/{kind}/{record.Id}", record);
    }
}
