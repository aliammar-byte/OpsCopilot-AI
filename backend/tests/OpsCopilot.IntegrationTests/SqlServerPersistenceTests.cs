using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using OpsCopilot.Domain;
using OpsCopilot.Api;
using OpsCopilot.Infrastructure;

namespace OpsCopilot.IntegrationTests;

public sealed class SqlServerFactAttribute : FactAttribute
{
    public SqlServerFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OPSCOPILOT_TEST_SQL_CONNECTION")))
            Skip = "Set OPSCOPILOT_TEST_SQL_CONNECTION to run against SQL Server.";
    }
}

public sealed class SqlServerPersistenceTests
{
    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task RetryingSqlStrategyRollsBackTransaction()
    {
        var connection = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("OPSCOPILOT_TEST_SQL_CONNECTION")!);
        Assert.True(connection.DataSource.StartsWith("127.0.0.1", StringComparison.Ordinal) || connection.DataSource.StartsWith("localhost", StringComparison.OrdinalIgnoreCase));
        var options = new DbContextOptionsBuilder<OpsDbContext>().UseSqlServer(connection.ConnectionString, x => x.EnableRetryOnFailure()).Options;
        await using var db = new OpsDbContext(options);
        var workspace = new Workspace { Name = "Retry rollback probe" };
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            db.Workspaces.Add(workspace);
            await db.SaveChangesAsync();
            throw new InvalidOperationException("Rollback probe");
        }));
        db.ChangeTracker.Clear();
        Assert.False(await db.Workspaces.AsNoTracking().AnyAsync(x => x.Id == workspace.Id));
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task SqlHistoryFeedsForecastAndAnomalyModels()
    {
        var source = Environment.GetEnvironmentVariable("OPSCOPILOT_TEST_SQL_CONNECTION")!;
        var builder = new SqlConnectionStringBuilder(source) { InitialCatalog = $"OpsCopilotAnalytics_{Guid.NewGuid():N}" };
        var options = new DbContextOptionsBuilder<OpsDbContext>().UseSqlServer(builder.ConnectionString).Options;
        await using var db = new OpsDbContext(options);
        try
        {
            await db.Database.MigrateAsync();
            var workspace = new Workspace { Name = "Analytics test" };
            var member = new Member
            {
                WorkspaceId = workspace.Id,
                Email = $"analytics-{Guid.NewGuid():N}@example.test",
                Name = "Analytics Tester",
                PasswordHash = "test",
                Role = "admin"
            };
            var product = new ProductRecord { WorkspaceId = workspace.Id, Title = "Paper", Quantity = 1000 };
            db.Workspaces.Add(workspace);
            db.Members.Add(member);
            db.Records.Add(product);
            for (var day = 0; day < 15; day++)
                for (var sample = 0; sample < 2; sample++)
                    db.InventoryMovements.Add(new InventoryMovement
                    {
                        WorkspaceId = workspace.Id,
                        ProductId = product.Id,
                        ActorId = member.Id,
                        Delta = -(day % 4 + 1),
                        Reason = "consumption",
                        CreatedAt = DateTime.UtcNow.Date.AddDays(-day).AddHours(12 + sample)
                    });
            for (var index = 0; index < 40; index++)
                db.Records.Add(new ExpenseRecord
                {
                    WorkspaceId = workspace.Id,
                    Title = $"Expense {index}",
                    Status = "approved",
                    Amount = index == 39 ? 1000 : 25,
                    CreatedAt = DateTime.UtcNow.AddDays(-40 + index)
                });
            await db.SaveChangesAsync();
            await using var reloaded = new OpsDbContext(options);
            var since = DateTime.UtcNow.Date.AddDays(-89);
            var movements = await reloaded.InventoryMovements.AsNoTracking().Where(x => x.WorkspaceId == workspace.Id &&
                x.ProductId == product.Id && x.Reason == "consumption" && x.CreatedAt >= since).ToListAsync();
            Assert.Equal(30, movements.Count);
            var daily = Enumerable.Range(0, 90).Select(offset =>
                (float)movements.Where(x => x.CreatedAt.Date == since.AddDays(offset)).Sum(x => -x.Delta)).ToArray();
            var forecast = PredictiveModels.Forecast(daily);
            Assert.Equal(7, forecast.Length);
            Assert.All(forecast, value => Assert.True(float.IsFinite(value) && value >= 0));
            var amounts = await reloaded.Records.AsNoTracking().Where(x => x.WorkspaceId == workspace.Id &&
                x.Kind == "expense" && x.Status == "approved").OrderBy(x => x.CreatedAt).Select(x => x.Amount!.Value).ToListAsync();
            Assert.Equal(40, PredictiveModels.ExpenseSpikes(amounts.Select(x => (float)x).ToArray()).Length);
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task ModuleMigrationPreservesLegacyRows()
    {
        var source = Environment.GetEnvironmentVariable("OPSCOPILOT_TEST_SQL_CONNECTION")!;
        var builder = new SqlConnectionStringBuilder(source) { InitialCatalog = $"OpsCopilotUpgrade_{Guid.NewGuid():N}" };
        var options = new DbContextOptionsBuilder<OpsDbContext>().UseSqlServer(builder.ConnectionString).Options;
        await using var db = new OpsDbContext(options);
        try
        {
            await db.Database.MigrateAsync("20261226031144_IntroduceTypedOperationalRecords");
            var workspace = new Workspace { Name = "Upgrade test" };
            db.Workspaces.Add(workspace);
            await db.SaveChangesAsync();
            var recordId = Guid.NewGuid();
            var now = DateTime.UtcNow;
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO Records (Id, WorkspaceId, Kind, Title, Status, CreatedAt, UpdatedAt) VALUES ({recordId}, {workspace.Id}, {"product"}, {"Existing item"}, {"open"}, {now}, {now})");
            await db.Database.MigrateAsync();
            await using var verified = new OpsDbContext(options);
            var item = await verified.Records.AsNoTracking().SingleAsync(x => x.Id == recordId && x.WorkspaceId == workspace.Id);
            Assert.Equal("Existing item", Assert.IsType<ProductRecord>(item).Title);
            Assert.Null(((ProductRecord)item).Unit);
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task MigrationsPersistAndIsolateWorkspaceRecords()
    {
        var source = Environment.GetEnvironmentVariable("OPSCOPILOT_TEST_SQL_CONNECTION")!;
        var builder = new SqlConnectionStringBuilder(source) { InitialCatalog = $"OpsCopilotTest_{Guid.NewGuid():N}" };
        var options = new DbContextOptionsBuilder<OpsDbContext>().UseSqlServer(builder.ConnectionString).Options;
        await using var db = new OpsDbContext(options);
        try
        {
            await db.Database.MigrateAsync();
            var applied = await db.Database.GetAppliedMigrationsAsync();
            Assert.Contains(applied, x => x.EndsWith("AddDemoWorkspaces", StringComparison.Ordinal));
            Assert.Contains(applied, x => x.EndsWith("IntroduceTypedOperationalRecords", StringComparison.Ordinal));
            Assert.Contains(applied, x => x.EndsWith("AddModuleSpecificDetails", StringComparison.Ordinal));
            var first = new Workspace { Name = "First test workspace" };
            var second = new Workspace { Name = "Second test workspace" };
            db.Workspaces.AddRange(first, second);
            db.Records.Add(new PurchaseRecord
            {
                WorkspaceId = first.Id,
                Title = "Paper",
                Status = "pending",
                Amount = 20,
                NeededOn = new DateOnly(2027, 1, 10)
            });
            await db.SaveChangesAsync();
            var reservations = await Task.WhenAll(Enumerable.Range(0, 10).Select(async _ =>
            {
                await using var quotaDb = new OpsDbContext(options);
                return await new AiQuotaService(quotaDb).ReserveAsync(first.Id, true, CancellationToken.None);
            }));
            Assert.Equal(5, reservations.Count(x => x));

            await using var reloaded = new OpsDbContext(options);
            Assert.Equal(1, await reloaded.Records.CountAsync(x => x.WorkspaceId == first.Id && x.Kind == "purchase"));
            Assert.Equal(0, await reloaded.Records.CountAsync(x => x.WorkspaceId == second.Id));
            var record = await reloaded.Records.SingleAsync(x => x.WorkspaceId == first.Id);
            Assert.Equal(new DateOnly(2027, 1, 10), Assert.IsType<PurchaseRecord>(record).NeededOn);
            record.Status = "approved";
            await reloaded.SaveChangesAsync();
            await using var verified = new OpsDbContext(options);
            Assert.Equal("approved", await verified.Records.Where(x => x.WorkspaceId == first.Id).Select(x => x.Status).SingleAsync());
            verified.Records.Add(new EmployeeRecord
            {
                WorkspaceId = second.Id,
                Title = "Invalid link",
                RelatedRecordId = record.Id
            });
            await Assert.ThrowsAsync<DbUpdateException>(() => verified.SaveChangesAsync());
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }
}
