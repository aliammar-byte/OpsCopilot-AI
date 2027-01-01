using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OpsCopilot.Application;
using OpsCopilot.Infrastructure;

namespace OpsCopilot.Api;

public static class ImportEndpoints
{
    public static void MapImportEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/integrations/capabilities", (ClaimsPrincipal user) => Results.Ok(new
        {
            protocol = "REST",
            version = 1,
            authentication = "Bearer JWT from /api/auth/login",
            maximumBatchRows = 50,
            modules = RecordKinds.Allowed.Where(kind => RecordKinds.CanCreate(kind, user.FindFirstValue(ClaimTypes.Role) ?? "")).Order(),
            revocation = "Deactivate the dedicated member in Administration; existing tokens are checked against active membership on every request.",
            imports = "/api/imports/execute",
            templates = "/api/imports/template/workspace/json"
        }));
        api.MapPost("/imports/execute", async (HttpRequest request, ClaimsPrincipal user, IServiceScopeFactory scopes, CancellationToken ct) =>
        {
            IReadOnlyList<ImportFiles.Row> rows;
            try { rows = ImportFiles.Parse(await ReadBytesAsync(request, ct), "json"); }
            catch (FormatException error) { return Results.BadRequest(new { error = error.Message }); }
            if (ScopeError(rows, request) is { } scopeError) return Results.BadRequest(new { error = scopeError });
            if (rows.Count > 50) return Results.BadRequest(new { error = "Execute at most 50 rows per request. Retain source IDs between requests." });
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            var results = new List<object>();
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<OpsDbContext>();
            var workflows = scope.ServiceProvider.GetRequiredService<WorkflowRunner>();
            var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
            try
            {
                // Keep this connection for the batch even when pooling is disabled on the hosted database.
                await db.Database.CreateExecutionStrategy().ExecuteAsync(
                    token => db.Database.OpenConnectionAsync(token), timeout.Token);
                foreach (var row in rows.OrderBy(row => row.Kind is "department" or "supplier" ? 0 : row.Kind is "employee" or "product" ? 1 : 2))
                {
                    timeout.Token.ThrowIfCancellationRequested();
                    db.ChangeTracker.Clear();
                    var data = row.Data;
                    if (!string.IsNullOrWhiteSpace(row.RelatedExternalId))
                    {
                        var relatedKind = RecordKinds.RelatedKind(row.Kind);
                        if (relatedKind is null || data.RelatedRecordId is not null)
                        {
                            results.Add(new { row.Number, row.Kind, row.ExternalId, status = 400, detail = (object)"Use either relatedExternalId or relatedRecordId for a supported relationship." });
                            continue;
                        }
                        var workspace = user.FindFirstValue("workspace");
                        var relatedId = new Guid(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes($"{workspace}:{relatedKind}:{row.RelatedExternalId}"))[..16]);
                        data = data with { RelatedRecordId = relatedId };
                    }
                    var result = await RecordCreation.CreateAsync(row.Kind, data, user, db, workflows, logger, timeout.Token, row.ExternalId);
                    results.Add(new { row.Number, row.Kind, row.ExternalId, status = result is Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult ? 403 : (result as IStatusCodeHttpResult)?.StatusCode ?? 200, detail = result is Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult ? new { error = "You cannot import this module." } : (result as IValueHttpResult)?.Value });
                }
                return Results.Ok(new { results, interrupted = false });
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested && !ct.IsCancellationRequested)
            {
                logger.LogWarning("Import batch reached its time limit with {ConfirmedRows} confirmed rows. Trace: {TraceId}", results.Count, request.HttpContext.TraceIdentifier);
                return Results.Ok(new { results, interrupted = true });
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                logger.LogError(error, "Import batch failed with {ConfirmedRows} confirmed rows. Trace: {TraceId}", results.Count, request.HttpContext.TraceIdentifier);
                throw;
            }
        }).RequireRateLimiting("imports").WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(ImportFiles.MaxBytes));
        api.MapGet("/imports/template/{kind}/{format}", (string kind, string format, ClaimsPrincipal user) =>
        {
            kind = kind.ToLowerInvariant();
            if (kind != "workspace" && !RecordKinds.Allowed.Contains(kind)) return Results.NotFound();
            var role = user.FindFirstValue(ClaimTypes.Role) ?? "";
            var kinds = kind == "workspace" ? RecordKinds.Allowed.Where(x => RecordKinds.CanCreate(x, role)).Order().ToArray() : [kind];
            if (kinds.Length == 0 || kinds.Any(x => !RecordKinds.CanCreate(x, role))) return Results.Forbid();
            if (format == "json") return Results.File(JsonSerializer.SerializeToUtf8Bytes(new
            {
                version = ImportFiles.Version,
                rows = kinds.Select(x => new { kind = x, externalId = x + "-001", data = new { title = "Example " + x } })
            }, new JsonSerializerOptions { WriteIndented = true }), "application/json", $"opscopilot-{kind}-v1.json");
            if (format != "csv") return Results.BadRequest(new { error = "Choose csv or json." });
            return Results.File(Encoding.UTF8.GetBytes(string.Join(',', ImportFiles.Columns) + "\r\n" +
                string.Join("\r\n", kinds.Select(x => $"1,{x},{x}-001,,Example {x}" + new string(',', ImportFiles.Columns.Length - 5))) + "\r\n"),
                "text/csv; charset=utf-8", $"opscopilot-{kind}-v1.csv");
        });
        api.MapPost("/imports/preview/{format}", async (string format, HttpRequest request, ClaimsPrincipal user, CancellationToken ct) =>
        {
            if (request.ContentLength > ImportFiles.MaxBytes) return Results.StatusCode(413);
            using var buffer = new MemoryStream();
            var chunk = new byte[8192];
            int read;
            while ((read = await request.Body.ReadAsync(chunk, ct)) > 0)
            {
                if (buffer.Length + read > ImportFiles.MaxBytes) return Results.StatusCode(413);
                await buffer.WriteAsync(chunk.AsMemory(0, read), ct);
            }
            try
            {
                var rows = ImportFiles.Parse(buffer.ToArray(), format);
                if (ScopeError(rows, request) is { } scopeError) return Results.BadRequest(new { error = scopeError });
                var role = user.FindFirstValue(ClaimTypes.Role) ?? "";
                return Results.Ok(new
                {
                    version = ImportFiles.Version,
                    rows = rows.Select(row => new
                    {
                        row.Number,
                        row.Kind,
                        row.ExternalId,
                        row.Data,
                        row.RelatedExternalId,
                        error = !RecordKinds.CanCreate(row.Kind, role) ? "You cannot import this module." :
                            (RecordKinds.ValidateFields(row.Kind, row.Data.Title, row.Data.Description, row.Data.Amount, row.Data.Quantity) ??
                             RecordKinds.ValidateModuleFields(row.Kind, row.Data.Code, row.Data.ContactEmail, row.Data.StartOn, row.Data.EndOn, row.Data.DueOn, row.Data.OccurredOn, row.Data.ReorderLevel) ??
                             RecordKinds.ValidateDetailFields(row.Kind, row.Data.CostCenter, row.Data.JobTitle, row.Data.Reason, row.Data.Unit, row.Data.Phone, row.Data.NeededOn, row.Data.Category, row.Data.Priority))?.Message
                    })
                });
            }
            catch (FormatException error) { return Results.BadRequest(new { error = error.Message }); }
        });
    }
    private static string? ScopeError(IReadOnlyList<ImportFiles.Row> rows, HttpRequest request)
    {
        var kind = request.Query["kind"].ToString();
        if (string.IsNullOrEmpty(kind) || kind == "workspace") return null;
        if (!RecordKinds.Allowed.Contains(kind)) return "Unknown import module.";
        return rows.Any(row => row.Kind != kind) ? $"This import accepts only {kind} records. Use Workspace import for mixed data." : null;
    }

    private static async Task<byte[]> ReadBytesAsync(HttpRequest request, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int count;
        while ((count = await request.Body.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + count > ImportFiles.MaxBytes) throw new FormatException("File exceeds the 2 MiB limit.");
            await buffer.WriteAsync(chunk.AsMemory(0, count), ct);
        }
        return buffer.ToArray();
    }

}
