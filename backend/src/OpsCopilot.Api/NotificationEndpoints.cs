using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using OpsCopilot.Infrastructure;

namespace OpsCopilot.Api;

public static class NotificationEndpoints
{
    public static void MapNotificationEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/notifications", async (ClaimsPrincipal user, OpsDbContext db, CancellationToken ct) =>
        {
            var workspace = Guid.Parse(user.FindFirstValue("workspace")!);
            var member = Guid.Parse(user.FindFirstValue(JwtRegisteredClaimNames.Sub)!);
            return Results.Ok(await db.Notifications.AsNoTracking().Where(x => x.WorkspaceId == workspace && x.MemberId == member)
                .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Take(100).ToListAsync(ct));
        });
        api.MapPost("/notifications/{id:guid}/read", async (Guid id, ClaimsPrincipal user, OpsDbContext db, CancellationToken ct) =>
        {
            var workspace = Guid.Parse(user.FindFirstValue("workspace")!);
            var member = Guid.Parse(user.FindFirstValue(JwtRegisteredClaimNames.Sub)!);
            var notification = await db.Notifications.SingleOrDefaultAsync(x => x.Id == id && x.WorkspaceId == workspace && x.MemberId == member, ct);
            if (notification is null) return Results.NotFound();
            notification.Read = true; await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
    }
}
