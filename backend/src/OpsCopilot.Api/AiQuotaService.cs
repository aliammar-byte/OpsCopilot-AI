using Microsoft.EntityFrameworkCore;
using OpsCopilot.Domain;
using OpsCopilot.Infrastructure;

namespace OpsCopilot.Api;

public sealed class AiQuotaService(OpsDbContext db)
{
    public async Task<bool> ReserveAsync(Guid workspace, bool isDemo, CancellationToken ct)
    {
        var limit = isDemo ? 5 : 50;
        var day = DateOnly.FromDateTime(DateTime.UtcNow);
        var updated = await IncrementExistingAsync(workspace, day, limit, ct);
        if (updated) return true;
        if (await db.AiDailyQuotas.AnyAsync(x => x.WorkspaceId == workspace && x.Day == day, ct)) return false;

        var previous = await db.AiUsageEvents.CountAsync(x => x.WorkspaceId == workspace && x.CreatedAt >= DateTime.UtcNow.Date, ct);
        if (previous >= limit) return false;
        var quota = new AiDailyQuota { WorkspaceId = workspace, Day = day, ReservedRequests = previous + 1 };
        db.AiDailyQuotas.Add(quota);
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException)
        {
            db.Entry(quota).State = EntityState.Detached;
            return await IncrementExistingAsync(workspace, day, limit, ct);
        }
    }

    private async Task<bool> IncrementExistingAsync(Guid workspace, DateOnly day, int limit, CancellationToken ct) =>
        await db.AiDailyQuotas.Where(x => x.WorkspaceId == workspace && x.Day == day && x.ReservedRequests < limit)
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.ReservedRequests, x => x.ReservedRequests + 1), ct) == 1;
}
