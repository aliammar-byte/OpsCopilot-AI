using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace OpsCopilot.Infrastructure;

public sealed class OpsDbContextFactory : IDesignTimeDbContextFactory<OpsDbContext>
{
    public OpsDbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("ConnectionStrings__Database")
            ?? throw new InvalidOperationException("ConnectionStrings__Database is required for migrations.");
        return new OpsDbContext(new DbContextOptionsBuilder<OpsDbContext>().UseSqlServer(connection).Options);
    }
}
