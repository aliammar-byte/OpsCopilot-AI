using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.EntityFrameworkCore;
using OpsCopilot.Domain;
using OpsCopilot.Infrastructure;

namespace OpsCopilot.Api;

public sealed record ChangeWorkspace(string Name);
public sealed record AddMember(string Name, string Email, string Password, string Role);
public sealed record ChangeMember(string Role, bool IsActive);

public static class WorkspaceEndpoints
{
    public static void MapWorkspaceEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/workspace", async (ClaimsPrincipal user, OpsDbContext db, IDistributedCache cache, ILogger<Program> logger, CancellationToken ct) =>
        {
            var workspace = Guid.Parse(user.FindFirstValue("workspace")!);
            var key = $"workspace:{workspace:N}";
            try
            {
                var cached = await cache.GetStringAsync(key, ct);
                if (cached is not null) return Results.Ok(JsonSerializer.Deserialize<Workspace>(cached));
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                logger.LogWarning(error, "Workspace cache read failed for {WorkspaceId}", workspace);
            }
            var entity = await db.Workspaces.AsNoTracking().SingleAsync(x => x.Id == workspace, ct);
            try
            {
                await cache.SetStringAsync(key, JsonSerializer.Serialize(entity), new DistributedCacheEntryOptions
                { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(1) }, ct);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                logger.LogWarning(error, "Workspace cache write failed for {WorkspaceId}", workspace);
            }
            return Results.Ok(entity);
        });
        api.MapPatch("/workspace", async (ChangeWorkspace input, ClaimsPrincipal user, OpsDbContext db, IDistributedCache cache, ILogger<Program> logger, CancellationToken ct) =>
        {
            if (!user.IsInRole("admin")) return Results.Forbid();
            if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Trim().Length > 160) return Results.BadRequest(new { error = "Workspace name must contain 1 to 160 characters." });
            var workspace = Guid.Parse(user.FindFirstValue("workspace")!);
            var entity = await db.Workspaces.SingleAsync(x => x.Id == workspace, ct);
            entity.Name = input.Name.Trim(); await db.SaveChangesAsync(ct);
            try { await cache.RemoveAsync($"workspace:{workspace:N}", ct); }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                logger.LogWarning(error, "Workspace cache invalidation failed for {WorkspaceId}", workspace);
            }
            return Results.Ok(entity);
        });
        api.MapGet("/members", async (ClaimsPrincipal user, OpsDbContext db, CancellationToken ct) =>
        {
            if (!user.IsInRole("admin") && !user.IsInRole("manager")) return Results.Forbid();
            var workspace = Guid.Parse(user.FindFirstValue("workspace")!);
            return Results.Ok(await db.Members.AsNoTracking().Where(x => x.WorkspaceId == workspace)
                .OrderBy(x => x.Name).Select(x => new { x.Id, x.Name, x.Email, x.Role, x.IsActive }).ToListAsync(ct));
        });
        api.MapPost("/members", async (AddMember input, ClaimsPrincipal user, OpsDbContext db, IPasswordHasher<Member> hasher, CancellationToken ct) =>
        {
            if (!user.IsInRole("admin")) return Results.Forbid();
            if (string.IsNullOrWhiteSpace(input.Name) || string.IsNullOrWhiteSpace(input.Email) ||
                string.IsNullOrWhiteSpace(input.Password) || string.IsNullOrWhiteSpace(input.Role))
                return Results.BadRequest(new { error = "Name, email, password and role are required." });
            var email = input.Email.Trim().ToLowerInvariant();
            if (input.Name.Trim().Length is < 2 or > 160 || !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email) ||
                input.Password.Length < 12 || input.Role is not ("admin" or "manager" or "member"))
                return Results.BadRequest(new { error = "Invalid member fields." });
            if (await db.Members.AnyAsync(x => x.Email == email, ct)) return Results.Conflict(new { error = "Email already registered." });
            var workspace = Guid.Parse(user.FindFirstValue("workspace")!);
            var member = new Member { WorkspaceId = workspace, Name = input.Name.Trim(), Email = email, Role = input.Role, PasswordHash = "" };
            member.PasswordHash = hasher.HashPassword(member, input.Password);
            db.Members.Add(member);
            db.AuditEvents.Add(new AuditEvent { WorkspaceId = workspace, ActorId = Guid.Parse(user.FindFirstValue(JwtRegisteredClaimNames.Sub)!), Action = "member.created" });
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/members/{member.Id}", new { member.Id, member.Name, member.Email, member.Role });
        });
        api.MapPatch("/members/{id:guid}", async (Guid id, ChangeMember input, ClaimsPrincipal user, OpsDbContext db, CancellationToken ct) =>
        {
            if (!user.IsInRole("admin")) return Results.Forbid();
            if (input.Role is not ("admin" or "manager" or "member")) return Results.BadRequest(new { error = "Invalid role." });
            var workspace = Guid.Parse(user.FindFirstValue("workspace")!);
            var member = await db.Members.SingleOrDefaultAsync(x => x.Id == id && x.WorkspaceId == workspace, ct);
            if (member is null) return Results.NotFound();
            if (member.Role == "admin" && (input.Role != "admin" || !input.IsActive) &&
                await db.Members.CountAsync(x => x.WorkspaceId == workspace && x.Role == "admin" && x.IsActive, ct) <= 1)
                return Results.Conflict(new { error = "The workspace must retain an active admin." });
            member.Role = input.Role; member.IsActive = input.IsActive;
            if (!input.IsActive) await db.RefreshTokens.Where(x => x.MemberId == id && x.RevokedAt == null)
                .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.RevokedAt, DateTime.UtcNow), ct);
            db.AuditEvents.Add(new AuditEvent { WorkspaceId = workspace, ActorId = Guid.Parse(user.FindFirstValue(JwtRegisteredClaimNames.Sub)!), Action = "member.updated" });
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { member.Id, member.Name, member.Email, member.Role, member.IsActive });
        });
    }
}
