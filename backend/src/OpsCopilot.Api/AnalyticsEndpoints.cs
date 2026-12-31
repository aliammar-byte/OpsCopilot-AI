using System.Data;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.ML;
using Microsoft.ML.Data;
using Microsoft.ML.Transforms.TimeSeries;
using OpsCopilot.Domain;
using OpsCopilot.Infrastructure;

namespace OpsCopilot.Api;

public sealed record AddMovement(int Delta, string Reason);
public sealed class TimePoint { public float Value { get; set; } }
public sealed class ForecastOutput { [VectorType(7)] public float[] Forecast { get; set; } = []; }
public sealed class SpikeOutput { [VectorType(3)] public double[] Prediction { get; set; } = []; }

public static class AnalyticsEndpoints
{
    public static void MapAnalyticsEndpoints(this RouteGroupBuilder api)
    {
        api.MapPost("/inventory/{id:guid}/movements", async (Guid id, AddMovement input, ClaimsPrincipal user, OpsDbContext db, CancellationToken ct) =>
        {
            if (!user.IsInRole("admin") && !user.IsInRole("manager")) return Results.Forbid();
            if (input.Delta is < -100000 or > 100000 or 0)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["delta"] = ["Change must be a nonzero whole number within 100,000 units."] });
            if (input.Reason is not ("consumption" or "restock" or "adjustment"))
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["reason"] = ["Select consumption, restock, or adjustment."] });
            var workspace = Guid.Parse(user.FindFirstValue("workspace")!);
            var member = Guid.Parse(user.FindFirstValue(JwtRegisteredClaimNames.Sub)!);
            var movementId = Guid.NewGuid();
            return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                var existing = await db.InventoryMovements.AsNoTracking().SingleOrDefaultAsync(x => x.Id == movementId && x.WorkspaceId == workspace, ct);
                if (existing is not null)
                {
                    var quantity = await db.Records.AsNoTracking().Where(x => x.Id == id && x.WorkspaceId == workspace).Select(x => x.Quantity).SingleAsync(ct);
                    return (IResult)Results.Created($"/api/inventory/{id}/movements/{movementId}", new { Id = movementId, Quantity = quantity });
                }
                await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
                var product = await db.Records.SingleOrDefaultAsync(x => x.Id == id && x.WorkspaceId == workspace && x.Kind == "product", ct);
                if (product is null) return Results.NotFound();
                var next = (long)(product.Quantity ?? 0) + input.Delta;
                if (next is < 0 or > 100000000) return Results.Conflict(new { error = "Movement would create an invalid stock quantity." });
                product.Quantity = (int)next; product.UpdatedAt = DateTime.UtcNow;
                var movement = new InventoryMovement { Id = movementId, WorkspaceId = workspace, ProductId = id, ActorId = member, Delta = input.Delta, Reason = input.Reason };
                db.InventoryMovements.Add(movement);
                db.AuditEvents.Add(new AuditEvent { WorkspaceId = workspace, ActorId = member, Action = "inventory.moved", RecordId = id });
                await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
                return Results.Created($"/api/inventory/{id}/movements/{movement.Id}", new { movement.Id, product.Quantity });
            });
        });
        api.MapGet("/inventory/{id:guid}/movements", async (Guid id, ClaimsPrincipal user, OpsDbContext db, CancellationToken ct) =>
        {
            var workspace = Guid.Parse(user.FindFirstValue("workspace")!);
            if (!await db.Records.AnyAsync(x => x.Id == id && x.WorkspaceId == workspace && x.Kind == "product", ct)) return Results.NotFound();
            return Results.Ok(await db.InventoryMovements.AsNoTracking().Where(x => x.WorkspaceId == workspace && x.ProductId == id)
                .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Take(100).ToListAsync(ct));
        });
        api.MapGet("/analytics/inventory/{id:guid}/forecast", async (Guid id, ClaimsPrincipal user, OpsDbContext db, CancellationToken ct) =>
        {
            var workspace = Guid.Parse(user.FindFirstValue("workspace")!);
            if (!await db.Records.AnyAsync(x => x.Id == id && x.WorkspaceId == workspace && x.Kind == "product", ct)) return Results.NotFound();
            var since = DateTime.UtcNow.Date.AddDays(-89);
            var movements = await db.InventoryMovements.AsNoTracking().Where(x => x.WorkspaceId == workspace && x.ProductId == id && x.Reason == "consumption" && x.CreatedAt >= since)
                .Select(x => new { x.CreatedAt, x.Delta }).ToListAsync(ct);
            var days = Enumerable.Range(0, 90).Select(offset => since.AddDays(offset)).ToArray();
            var amounts = days.Select(day => (float)movements.Where(x => x.CreatedAt.Date == day).Sum(x => -x.Delta)).ToArray();
            if (movements.Count < 30 || days.Count(day => amounts[(day - since).Days] > 0) < 15)
                return Results.Ok(new { available = false, reason = "At least 30 consumption movements across 15 days are required." });
            var forecast = PredictiveModels.Forecast(amounts);
            return Results.Ok(new { available = true, method = "ML.NET SSA", horizonDays = 7, predictedDailyConsumption = forecast, trainingDays = 90 });
        });
        api.MapGet("/analytics/expenses/anomalies", async (ClaimsPrincipal user, OpsDbContext db, CancellationToken ct) =>
        {
            var expenses = await RecordVisibility.Query(db, user).Where(x => x.Kind == "expense" && x.Status == "approved" && x.Amount != null)
                .OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).Take(500).Select(x => new { x.Id, x.Title, x.Amount, x.CreatedAt }).ToListAsync(ct);
            if (expenses.Count < 30) return Results.Ok(new { available = false, reason = "At least 30 approved expenses are required." });
            var spikes = PredictiveModels.ExpenseSpikes(expenses.Select(x => (float)x.Amount!.Value).ToArray());
            return Results.Ok(new
            {
                available = true,
                method = "ML.NET IID spike detection",
                items = expenses.Zip(spikes)
                .Where(x => x.Second).Select(x => new { x.First.Id, x.First.Title, x.First.Amount, x.First.CreatedAt }).ToArray()
            });
        });
        api.MapGet("/analytics/alerts", async (ClaimsPrincipal user, OpsDbContext db, CancellationToken ct) =>
        {
            var workspace = Guid.Parse(user.FindFirstValue("workspace")!);
            var cutoff = DateTime.UtcNow.AddHours(-48);
            var lowStock = await db.Records.AsNoTracking().Where(x => x.WorkspaceId == workspace && x.Kind == "product" && x.Quantity <= (x.ReorderLevel ?? 10))
                .OrderBy(x => x.Id).Select(x => new { x.Id, x.Title, x.Quantity }).Take(100).ToListAsync(ct);
            var overdue = await RecordVisibility.Query(db, user).Where(x => x.Status == "pending" && x.CreatedAt < cutoff)
                .OrderBy(x => x.Id).Select(x => new { x.Id, x.Title, x.Kind, x.CreatedAt }).Take(100).ToListAsync(ct);
            return Results.Ok(new { lowStock, overdueApprovals = overdue, lowStockCount = lowStock.Count, overdueCount = overdue.Count });
        });
    }
}

public static class PredictiveModels
{
    public static float[] Forecast(float[] daily)
    {
        if (daily.Length < 30) throw new ArgumentException("At least 30 daily observations are required.");
        var ml = new MLContext(seed: 42);
        var data = ml.Data.LoadFromEnumerable(daily.Select(x => new TimePoint { Value = x }));
        var model = ml.Forecasting.ForecastBySsa(nameof(ForecastOutput.Forecast), nameof(TimePoint.Value),
            windowSize: 14, seriesLength: 30, trainSize: daily.Length, horizon: 7).Fit(data);
        using var engine = model.CreateTimeSeriesEngine<TimePoint, ForecastOutput>(ml);
        return engine.Predict().Forecast.Select(x => Math.Max(0, x)).ToArray();
    }

    public static bool[] ExpenseSpikes(float[] amounts)
    {
        if (amounts.Length < 30) throw new ArgumentException("At least 30 expenses are required.");
        var ml = new MLContext(seed: 42);
        var data = ml.Data.LoadFromEnumerable(amounts.Select(x => new TimePoint { Value = x }));
        var model = ml.Transforms.DetectIidSpike(nameof(SpikeOutput.Prediction), nameof(TimePoint.Value), confidence: 95.0, pvalueHistoryLength: 30).Fit(data);
        var predictions = model.Transform(data);
        return ml.Data.CreateEnumerable<SpikeOutput>(predictions, reuseRowObject: false).Select(x => x.Prediction.Length > 0 && x.Prediction[0] > 0).ToArray();
    }
}
