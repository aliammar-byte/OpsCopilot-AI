using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using OpsCopilot.Domain;
using OpsCopilot.Infrastructure;

namespace OpsCopilot.Api;

public static class RecordVisibility
{
    public static IQueryable<OperationalRecord> Query(OpsDbContext db, ClaimsPrincipal user)
    {
        var workspace = Guid.Parse(user.FindFirstValue("workspace")!);
        var member = Guid.Parse(user.FindFirstValue(System.IdentityModel.Tokens.Jwt.JwtRegisteredClaimNames.Sub)!);
        var query = db.Records.AsNoTracking().Where(x => x.WorkspaceId == workspace);
        if (user.IsInRole("member"))
            query = query.Where(x => x.Kind != "leave" && x.Kind != "expense" && x.Kind != "purchase" || x.OwnerId == member);
        return query;
    }
}
