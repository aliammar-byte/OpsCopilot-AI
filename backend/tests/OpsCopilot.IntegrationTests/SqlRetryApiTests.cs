using System.Data.Common;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OpsCopilot.Api;
using OpsCopilot.Domain;
using OpsCopilot.Infrastructure;

namespace OpsCopilot.IntegrationTests;

public sealed class SqlRetryApiTests
{
    private const string SigningKey = "LocalSqlRetryTestSigningKeyWithThirtyTwoBytes";

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task BulkDeletionReconcilesLostCommitAndPreservesOtherTenant()
    {
        await using var fixture = await SqlRetryFixture.CreateAsync();
        var first = new Workspace { Name = "Deletion workspace" };
        var second = new Workspace { Name = "Other workspace" };
        var owner = new Member { WorkspaceId = first.Id, Email = $"delete-{Guid.NewGuid():N}@example.test", Name = "Owner", PasswordHash = "unused", Role = "admin" };
        await using (var db = fixture.NewDb())
        {
            db.Workspaces.AddRange(first, second);
            db.Members.Add(owner);
            db.Records.Add(new TaskRecord { WorkspaceId = first.Id, OwnerId = owner.Id, Title = "Delete me" });
            db.Records.Add(new TaskRecord { WorkspaceId = second.Id, OwnerId = owner.Id, Title = "Keep me" });
            await db.SaveChangesAsync();
        }
        using var client = fixture.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", AuthTokens.Access(owner, SigningKey));
        var operationId = Guid.NewGuid();
        fixture.Factory.Fault.Arm();
        var response = await client.PostAsJsonAsync("/api/records/task/delete-all", new { phrase = "DELETE TASK", operationId });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, fixture.Factory.Fault.Injected);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/records/task/delete-all", new { phrase = "DELETE TASK", operationId })).StatusCode);
        await using var verified = fixture.NewDb();
        Assert.Equal(0, await verified.Records.CountAsync(x => x.WorkspaceId == first.Id));
        Assert.Equal(1, await verified.Records.CountAsync(x => x.WorkspaceId == second.Id));
        Assert.Equal(1, await verified.AuditEvents.CountAsync(x => x.WorkspaceId == first.Id && x.Action == "records.task.deleted_all"));
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task ThousandRowWorkspaceImportReplaysAndSeparatesTenantsWithoutPooling()
    {
        await using var fixture = await SqlRetryFixture.CreateAsync(pooling: false);
        using var client = fixture.Factory.CreateClient();
        var workspace = new Workspace { Name = "Large import" };
        var other = new Workspace { Name = "Separate import" };
        var members = new[] { workspace, other }.Select(w => new Member { WorkspaceId = w.Id, Email = $"bulk-{Guid.NewGuid():N}@example.test", Name = "Owner", PasswordHash = "unused", Role = "admin" }).ToArray();
        await using (var db = fixture.NewDb())
        {
            db.Workspaces.AddRange(workspace, other); db.Members.AddRange(members); await db.SaveChangesAsync();
        }
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", AuthTokens.Access(members[0], SigningKey));
        var kinds = new[] { "department", "supplier", "employee", "product", "purchase", "leave", "expense", "task", "policy", "document" };
        var rows = kinds.SelectMany(kind => Enumerable.Range(1, 100).Select(i => new
        {
            kind,
            externalId = $"{kind}-{i}",
            relatedExternalId = kind switch { "employee" => $"department-{i}", "product" => $"supplier-{i}", "purchase" => $"product-{i}", "leave" => $"employee-{i}", _ => (string?)null },
            data = new { title = $"Bulk {kind} {i}" }
        })).ToArray();
        var preview = await client.PostAsJsonAsync("/api/imports/preview/json", new { version = 1, rows });
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        Assert.All((await preview.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("rows").EnumerateArray(), r => Assert.Equal(JsonValueKind.Null, r.GetProperty("error").ValueKind));
        for (var attempt = 0; attempt < 2; attempt++)
        {
            foreach (var batch in rows.Chunk(50))
            {
                var opened = fixture.Factory.Connections.Opened;
                var response = await client.PostAsJsonAsync("/api/imports/execute", new { version = 1, rows = batch });
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                var body = await response.Content.ReadFromJsonAsync<JsonElement>();
                Assert.False(body.GetProperty("interrupted").GetBoolean());
                Assert.Equal(50, body.GetProperty("results").GetArrayLength());
                Assert.All(body.GetProperty("results").EnumerateArray(), r => Assert.Equal(attempt == 0 ? 201 : 200, r.GetProperty("status").GetInt32()));
                Assert.InRange(fixture.Factory.Connections.Opened - opened, 1, 3);
            }
        }
        await using var verified = fixture.NewDb();
        Assert.Equal(1000, await verified.Records.CountAsync(x => x.WorkspaceId == workspace.Id));
        Assert.Equal(1000, await verified.AuditEvents.CountAsync(x => x.WorkspaceId == workspace.Id && x.Action == "record.created"));
        Assert.Equal(300, await verified.Records.CountAsync(x => x.WorkspaceId == workspace.Id && x.Status == "pending"));
        Assert.Equal(400, await verified.Records.CountAsync(x => x.WorkspaceId == workspace.Id && x.RelatedRecordId != null));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", AuthTokens.Access(members[1], SigningKey));
        var own = await client.PostAsJsonAsync("/api/imports/execute", new { version = 1, rows = rows.Take(1) });
        Assert.Equal(201, (await own.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("results")[0].GetProperty("status").GetInt32());
        var foreignId = await verified.Records.Where(x => x.WorkspaceId == workspace.Id && x.Kind == "department").Select(x => x.Id).FirstAsync();
        var invalid = await client.PostAsJsonAsync("/api/imports/execute", new { version = 1, rows = new[] { new { kind = "employee", externalId = "foreign", data = new { title = "Foreign", relatedRecordId = foreignId } } } });
        Assert.Equal(400, (await invalid.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("results")[0].GetProperty("status").GetInt32());
        Assert.Equal(1, await verified.Records.CountAsync(x => x.WorkspaceId == other.Id));
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task ImportDeadlineReturnsConfirmedRowsAndReconcilesUnacknowledgedCommit()
    {
        await using var fixture = await SqlRetryFixture.CreateAsync(pooling: false);
        using var client = fixture.Factory.CreateClient();
        var workspace = new Workspace { Name = "Deadline import" };
        var member = new Member { WorkspaceId = workspace.Id, Email = $"deadline-{Guid.NewGuid():N}@example.test", Name = "Owner", PasswordHash = "unused", Role = "admin" };
        await using (var db = fixture.NewDb())
        {
            db.Workspaces.Add(workspace); db.Members.Add(member); await db.SaveChangesAsync();
        }
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", AuthTokens.Access(member, SigningKey));
        var rows = Enumerable.Range(1, 4).Select(i => new { kind = "task", externalId = $"deadline-{i}", data = new { title = i == 3 ? "" : $"Deadline {i}" } }).ToArray();
        fixture.Factory.Fault.BlockCommitUntilDeadline(2);
        var response = await client.PostAsJsonAsync("/api/imports/execute", new { version = 1, rows });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var partial = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(partial.GetProperty("interrupted").GetBoolean());
        Assert.Single(partial.GetProperty("results").EnumerateArray());
        await using var verified = fixture.NewDb();
        Assert.Equal(2, await verified.Records.CountAsync(x => x.WorkspaceId == workspace.Id));
        var retry = await client.PostAsJsonAsync("/api/imports/execute", new { version = 1, rows });
        var result = await retry.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(result.GetProperty("interrupted").GetBoolean());
        Assert.Equal(new[] { 200, 200, 400, 201 }, result.GetProperty("results").EnumerateArray().Select(r => r.GetProperty("status").GetInt32()));
        Assert.Equal(3, await verified.Records.CountAsync(x => x.WorkspaceId == workspace.Id));
        Assert.Equal(3, await verified.AuditEvents.CountAsync(x => x.WorkspaceId == workspace.Id && x.Action == "record.created"));
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task ImportsSurviveLostCommitAcknowledgementAndConcurrentReplay()
    {
        await using var fixture = await SqlRetryFixture.CreateAsync(pooling: false);
        using var client = fixture.Factory.CreateClient();
        var workspace = new Workspace { Name = "Import retry probe" };
        var member = new Member { WorkspaceId = workspace.Id, Email = $"import-sql-{Guid.NewGuid():N}@example.test", Name = "Import Tester", PasswordHash = "unused", Role = "admin" };
        await using (var db = fixture.NewDb())
        {
            db.Workspaces.Add(workspace); db.Members.Add(member); await db.SaveChangesAsync();
        }
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", AuthTokens.Access(member, SigningKey));
        var body = new { version = 1, rows = new[] { new { kind = "task", externalId = "durable-1", data = new { title = "Once only" } } } };
        fixture.Factory.Fault.Arm();
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/imports/execute", body)).StatusCode);
        Assert.Equal(1, fixture.Factory.Fault.Injected);
        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => client.PostAsJsonAsync("/api/imports/execute", body)));
        Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        var fresh = new { version = 1, rows = new[] { new { kind = "task", externalId = "concurrent-new", data = new { title = "Concurrent first creation" } } } };
        var firstCreates = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => client.PostAsJsonAsync("/api/imports/execute", fresh)));
        Assert.All(firstCreates, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        await using var verified = fixture.NewDb();
        Assert.Equal(2, await verified.Records.CountAsync(x => x.WorkspaceId == workspace.Id));
        Assert.Equal(2, await verified.AuditEvents.CountAsync(x => x.WorkspaceId == workspace.Id && x.Action == "record.created"));
        Assert.Equal(2, await verified.AuditEvents.CountAsync(x => x.WorkspaceId == workspace.Id && x.Action.StartsWith("import.")));
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task AmbiguousCommitDoesNotDuplicateInventoryApprovalOrAiAction()
    {
        await using var fixture = await SqlRetryFixture.CreateAsync();
        using var client = fixture.Factory.CreateClient();
        var workspace = new Workspace { Name = "Retry operation probe" };
        var member = new Member { WorkspaceId = workspace.Id, Email = $"retry-{Guid.NewGuid():N}@example.test", Name = "Retry Tester", PasswordHash = "unused", Role = "admin" };
        var product = new ProductRecord { WorkspaceId = workspace.Id, Title = "Paper", Quantity = 5 };
        var purchase = new PurchaseRecord { WorkspaceId = workspace.Id, Title = "Chairs", Status = "pending", Amount = 100 };
        var proposal = new AiActionProposal { WorkspaceId = workspace.Id, MemberId = member.Id, Action = "create_task", Title = "Check stock" };
        await using (var db = fixture.NewDb())
        {
            db.Workspaces.Add(workspace); db.Members.Add(member); db.Records.AddRange(product, purchase); db.AiActionProposals.Add(proposal);
            await db.SaveChangesAsync();
        }
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", AuthTokens.Access(member, SigningKey));

        fixture.Factory.Fault.Arm();
        var movement = await client.PostAsJsonAsync($"/api/inventory/{product.Id}/movements", new { delta = 2, reason = "restock" });
        Assert.Equal(HttpStatusCode.Created, movement.StatusCode);
        fixture.Factory.Fault.Arm();
        var approval = await client.PostAsync($"/api/approvals/{purchase.Id}/approved", null);
        Assert.Equal(HttpStatusCode.OK, approval.StatusCode);
        fixture.Factory.Fault.Arm();
        var action = await client.PostAsync($"/api/ai/proposals/{proposal.Id}/execute", null);
        Assert.Equal(HttpStatusCode.OK, action.StatusCode);
        Assert.Equal(3, fixture.Factory.Fault.Injected);

        await using var verified = fixture.NewDb();
        Assert.Equal(7, await verified.Records.Where(x => x.Id == product.Id).Select(x => x.Quantity).SingleAsync());
        Assert.Equal(1, await verified.InventoryMovements.CountAsync(x => x.ProductId == product.Id));
        Assert.Equal("approved", await verified.Records.Where(x => x.Id == purchase.Id).Select(x => x.Status).SingleAsync());
        Assert.Equal(1, await verified.AuditEvents.CountAsync(x => x.RecordId == purchase.Id && x.Action == "record.approved"));
        Assert.Equal(1, await verified.Records.CountAsync(x => x.WorkspaceId == workspace.Id && x.Kind == "task"));
        Assert.Equal(1, await verified.AuditEvents.CountAsync(x => x.WorkspaceId == workspace.Id && x.Action == "ai.proposal.executed"));
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task ConcurrentRequestsDoNotDuplicateStockDecisionsOrAiActions()
    {
        await using var fixture = await SqlRetryFixture.CreateAsync();
        var workspace = new Workspace { Name = "Concurrent operation probe" };
        var member = new Member { WorkspaceId = workspace.Id, Email = $"concurrent-{Guid.NewGuid():N}@example.test", Name = "Concurrency Tester", PasswordHash = "unused", Role = "admin" };
        var product = new ProductRecord { WorkspaceId = workspace.Id, Title = "Pens", Quantity = 5 };
        var purchase = new PurchaseRecord { WorkspaceId = workspace.Id, Title = "Tables", Status = "pending", Amount = 100 };
        var proposal = new AiActionProposal { WorkspaceId = workspace.Id, MemberId = member.Id, Action = "create_task", Title = "Review order" };
        await using (var db = fixture.NewDb())
        {
            db.Workspaces.Add(workspace); db.Members.Add(member); db.Records.AddRange(product, purchase); db.AiActionProposals.Add(proposal);
            await db.SaveChangesAsync();
        }
        using var first = fixture.Factory.CreateClient();
        using var second = fixture.Factory.CreateClient();
        foreach (var client in new[] { first, second })
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", AuthTokens.Access(member, SigningKey));
        var movements = await Task.WhenAll(first.PostAsJsonAsync($"/api/inventory/{product.Id}/movements", new { delta = 1, reason = "restock" }),
            second.PostAsJsonAsync($"/api/inventory/{product.Id}/movements", new { delta = 1, reason = "restock" }));
        Assert.All(movements, response => Assert.Equal(HttpStatusCode.Created, response.StatusCode));
        var approvals = await Task.WhenAll(first.PostAsync($"/api/approvals/{purchase.Id}/approved", null),
            second.PostAsync($"/api/approvals/{purchase.Id}/approved", null));
        Assert.Equal(1, approvals.Count(x => x.StatusCode == HttpStatusCode.OK));
        var actions = await Task.WhenAll(first.PostAsync($"/api/ai/proposals/{proposal.Id}/execute", null),
            second.PostAsync($"/api/ai/proposals/{proposal.Id}/execute", null));
        Assert.Equal(1, actions.Count(x => x.StatusCode == HttpStatusCode.OK));
        await using var verified = fixture.NewDb();
        Assert.Equal(7, await verified.Records.Where(x => x.Id == product.Id).Select(x => x.Quantity).SingleAsync());
        Assert.Equal(2, await verified.InventoryMovements.CountAsync(x => x.ProductId == product.Id));
        Assert.Equal(1, await verified.AuditEvents.CountAsync(x => x.RecordId == purchase.Id && x.Action == "record.approved"));
        Assert.Equal(1, await verified.Records.CountAsync(x => x.WorkspaceId == workspace.Id && x.Kind == "task"));
        Assert.Equal(1, await verified.AuditEvents.CountAsync(x => x.WorkspaceId == workspace.Id && x.Action == "ai.proposal.executed"));
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task AmbiguousRefreshCommitRotatesTokenOnce()
    {
        await using var fixture = await SqlRetryFixture.CreateAsync();
        var workspace = new Workspace { Name = "Refresh commit probe" };
        var member = new Member { WorkspaceId = workspace.Id, Email = $"refresh-{Guid.NewGuid():N}@example.test", Name = "Refresh Tester", PasswordHash = "unused", Role = "admin" };
        var original = AuthTokens.NewRefreshToken();
        await using (var db = fixture.NewDb())
        {
            db.Workspaces.Add(workspace); db.Members.Add(member);
            db.RefreshTokens.Add(new RefreshToken { WorkspaceId = workspace.Id, MemberId = member.Id, Hash = AuthTokens.Hash(original), ExpiresAt = DateTime.UtcNow.AddDays(1) });
            await db.SaveChangesAsync();
        }
        using var client = fixture.Factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        request.Headers.Add("Cookie", $"{AuthTokens.CookieName}={original}");
        fixture.Factory.Fault.Arm();
        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, fixture.Factory.Fault.Injected);
        await using var verified = fixture.NewDb();
        Assert.Equal(2, await verified.RefreshTokens.CountAsync(x => x.WorkspaceId == workspace.Id));
        Assert.Equal(1, await verified.RefreshTokens.CountAsync(x => x.WorkspaceId == workspace.Id && x.RevokedAt == null));
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task ConcurrentRefreshClaimsCreateAtMostOneReplacement()
    {
        await using var fixture = await SqlRetryFixture.CreateAsync();
        var workspace = new Workspace { Name = "Refresh race probe" };
        var member = new Member { WorkspaceId = workspace.Id, Email = $"refresh-race-{Guid.NewGuid():N}@example.test", Name = "Refresh Race Tester", PasswordHash = "unused", Role = "admin" };
        var original = AuthTokens.NewRefreshToken();
        await using (var db = fixture.NewDb())
        {
            db.Workspaces.Add(workspace); db.Members.Add(member);
            db.RefreshTokens.Add(new RefreshToken { WorkspaceId = workspace.Id, MemberId = member.Id, Hash = AuthTokens.Hash(original), ExpiresAt = DateTime.UtcNow.AddDays(1) });
            await db.SaveChangesAsync();
        }
        using var first = fixture.Factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        using var second = fixture.Factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        static HttpRequestMessage Refresh(string token)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
            request.Headers.Add("Cookie", $"{AuthTokens.CookieName}={token}");
            return request;
        }
        using var firstRequest = Refresh(original);
        using var secondRequest = Refresh(original);
        var responses = await Task.WhenAll(first.SendAsync(firstRequest), second.SendAsync(secondRequest));
        Assert.Equal(1, responses.Count(x => x.StatusCode == HttpStatusCode.OK));
        await using var verified = fixture.NewDb();
        Assert.Equal(2, await verified.RefreshTokens.CountAsync(x => x.WorkspaceId == workspace.Id));
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task ExpiredDemoCleanupPreservesOrdinaryAndActiveWorkspaces()
    {
        await using var fixture = await SqlRetryFixture.CreateAsync();
        var expired = new Workspace { Name = "Expired demo", IsDemo = true, ExpiresAt = DateTime.UtcNow.AddMinutes(-1) };
        var ordinary = new Workspace { Name = "Ordinary workspace", ExpiresAt = DateTime.UtcNow.AddMinutes(-1) };
        var active = new Workspace { Name = "Active demo", IsDemo = true, ExpiresAt = DateTime.UtcNow.AddHours(1) };
        await using (var db = fixture.NewDb())
        {
            db.Workspaces.AddRange(expired, ordinary, active);
            db.Records.AddRange(new TaskRecord { WorkspaceId = expired.Id, Title = "Remove me" },
                new TaskRecord { WorkspaceId = ordinary.Id, Title = "Preserve me" },
                new TaskRecord { WorkspaceId = active.Id, Title = "Still active" });
            await db.SaveChangesAsync();
        }
        fixture.Factory.Fault.Arm();
        using (var scope = fixture.Factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<DemoCleanupWorker>().RunDueAsync(CancellationToken.None);
        Assert.Equal(1, fixture.Factory.Fault.Injected);
        await using var verified = fixture.NewDb();
        Assert.False(await verified.Workspaces.AnyAsync(x => x.Id == expired.Id));
        Assert.False(await verified.Records.AnyAsync(x => x.WorkspaceId == expired.Id));
        Assert.True(await verified.Workspaces.AnyAsync(x => x.Id == ordinary.Id));
        Assert.Equal(1, await verified.Records.CountAsync(x => x.WorkspaceId == ordinary.Id));
        Assert.True(await verified.Workspaces.AnyAsync(x => x.Id == active.Id));
        Assert.Equal(1, await verified.Records.CountAsync(x => x.WorkspaceId == active.Id));
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task AmbiguousWorkflowCommitKeepsOneRunRecordAndNotification()
    {
        await using var fixture = await SqlRetryFixture.CreateAsync();
        var workspace = new Workspace { Name = "Workflow commit probe" };
        var member = new Member { WorkspaceId = workspace.Id, Email = $"workflow-{Guid.NewGuid():N}@example.test", Name = "Workflow Tester", PasswordHash = "unused", Role = "admin" };
        var product = new ProductRecord { WorkspaceId = workspace.Id, Title = "Low stock", Quantity = 5 };
        var workflow = new Workflow { WorkspaceId = workspace.Id, CreatedBy = member.Id, Title = "Restock low stock", Trigger = "event", Condition = "low_stock", Threshold = 10, Action = "prepare_purchase", Enabled = true };
        await using (var db = fixture.NewDb())
        {
            db.Workspaces.Add(workspace); db.Members.Add(member); db.Records.Add(product); db.Workflows.Add(workflow);
            await db.SaveChangesAsync();
        }
        using var scope = fixture.Factory.Services.CreateScope();
        fixture.Factory.Fault.Arm();
        var run = await scope.ServiceProvider.GetRequiredService<WorkflowRunner>().RunAsync(workflow.Id, "event:" + product.Id, CancellationToken.None);
        Assert.Equal("succeeded", run?.Status);
        Assert.Equal(1, fixture.Factory.Fault.Injected);
        await using var verified = fixture.NewDb();
        Assert.Equal(1, await verified.WorkflowExecutions.CountAsync(x => x.WorkflowId == workflow.Id));
        Assert.Equal(1, await verified.Records.CountAsync(x => x.WorkspaceId == workspace.Id && x.Kind == "purchase"));
        Assert.Equal(1, await verified.Notifications.CountAsync(x => x.WorkspaceId == workspace.Id && x.AlertKey != null && x.AlertKey.StartsWith($"workflow:{run!.Id}:")));
        Assert.Equal(1, await verified.AuditEvents.CountAsync(x => x.WorkspaceId == workspace.Id && x.Action == "workflow.record.created"));
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task ConcurrentWorkflowRunsShareExecutionAndNotification()
    {
        await using var fixture = await SqlRetryFixture.CreateAsync();
        var workspace = new Workspace { Name = "Concurrent workflow probe" };
        var member = new Member { WorkspaceId = workspace.Id, Email = $"workflow-race-{Guid.NewGuid():N}@example.test", Name = "Workflow Race Tester", PasswordHash = "unused", Role = "admin" };
        var product = new ProductRecord { WorkspaceId = workspace.Id, Title = "Low stock", Quantity = 5 };
        var workflow = new Workflow { WorkspaceId = workspace.Id, CreatedBy = member.Id, Title = "Restock low stock", Trigger = "event", Condition = "low_stock", Threshold = 10, Action = "prepare_purchase", Enabled = true };
        await using (var db = fixture.NewDb())
        {
            db.Workspaces.Add(workspace); db.Members.Add(member); db.Records.Add(product); db.Workflows.Add(workflow);
            await db.SaveChangesAsync();
        }
        using var first = fixture.Factory.Services.CreateScope();
        using var second = fixture.Factory.Services.CreateScope();
        var key = "event:" + product.Id;
        await Task.WhenAll(first.ServiceProvider.GetRequiredService<WorkflowRunner>().RunAsync(workflow.Id, key, CancellationToken.None),
            second.ServiceProvider.GetRequiredService<WorkflowRunner>().RunAsync(workflow.Id, key, CancellationToken.None));
        await using var verified = fixture.NewDb();
        Assert.Equal(1, await verified.WorkflowExecutions.CountAsync(x => x.WorkflowId == workflow.Id && x.RunKey == key));
        Assert.Equal(1, await verified.Records.CountAsync(x => x.WorkspaceId == workspace.Id && x.Kind == "purchase"));
        Assert.Equal(1, await verified.Notifications.CountAsync(x => x.WorkspaceId == workspace.Id && x.AlertKey != null && x.AlertKey.StartsWith("workflow:")));
    }

    private sealed class SqlRetryFixture(string connection) : IAsyncDisposable
    {
        public SqlRetryFactory Factory { get; } = new(connection);
        public OpsDbContext NewDb() => new(new DbContextOptionsBuilder<OpsDbContext>()
            .UseSqlServer(connection, sql => sql.EnableRetryOnFailure()).Options);

        public static async Task<SqlRetryFixture> CreateAsync(bool pooling = true)
        {
            var source = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("OPSCOPILOT_TEST_SQL_CONNECTION")!);
            source.Pooling = pooling;
            Assert.True(source.DataSource.StartsWith("127.0.0.1", StringComparison.Ordinal) || source.DataSource.StartsWith("localhost", StringComparison.OrdinalIgnoreCase));
            source.InitialCatalog = $"OpsCopilotRetry_{Guid.NewGuid():N}";
            var fixture = new SqlRetryFixture(source.ConnectionString);
            await using var db = fixture.NewDb();
            await db.Database.MigrateAsync();
            return fixture;
        }

        public async ValueTask DisposeAsync()
        {
            Factory.Dispose();
            await using var db = NewDb();
            await db.Database.EnsureDeletedAsync();
        }
    }

    private sealed class SqlRetryFactory : WebApplicationFactory<Program>
    {
        private readonly string connection;
        public CommitFaultInterceptor Fault { get; } = new();
        public ConnectionCounter Connections { get; } = new();

        public SqlRetryFactory(string connection)
        {
            this.connection = connection;
            Environment.SetEnvironmentVariable("ConnectionStrings__Database", connection);
            Environment.SetEnvironmentVariable("Jwt__SigningKey", SigningKey);
            Environment.SetEnvironmentVariable("Scheduler__Key", SigningKey);
            Environment.SetEnvironmentVariable("Scheduling__Mode", "external");
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Database"] = connection,
                ["Jwt:SigningKey"] = SigningKey,
                ["Scheduler:Key"] = SigningKey,
                ["Scheduling:Mode"] = "external"
            }));
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<OpsDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<OpsDbContext>>();
                services.AddDbContext<OpsDbContext>(options => options.UseSqlServer(connection, sql => sql.EnableRetryOnFailure())
                    .AddInterceptors(Fault, Connections));
            });
        }
    }

    private sealed class CommitFaultInterceptor : DbTransactionInterceptor
    {
        private int armed;
        private int commitsBeforeBlock;
        public int Injected { get; private set; }
        public void Arm() => Interlocked.Exchange(ref armed, 1);
        public void BlockCommitUntilDeadline(int commits) => commitsBeforeBlock = commits;

        public override async Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            if (commitsBeforeBlock > 0 && Interlocked.Decrement(ref commitsBeforeBlock) == 0)
                await Task.Delay(Timeout.Infinite, cancellationToken);
            if (Interlocked.Exchange(ref armed, 0) == 1)
            {
                Injected++;
                throw new TimeoutException("Injected lost commit acknowledgement after SQL Server committed.");
            }
            await base.TransactionCommittedAsync(transaction, eventData, cancellationToken);
        }
    }

    private sealed class ConnectionCounter : DbConnectionInterceptor
    {
        private int opened;
        public int Opened => opened;
        public override Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref opened);
            return Task.CompletedTask;
        }
    }
}
