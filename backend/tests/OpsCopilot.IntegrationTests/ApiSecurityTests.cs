using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using OpsCopilot.Infrastructure;
using OpsCopilot.Domain;
using OpsCopilot.Api;
using Microsoft.SemanticKernel.ChatCompletion;

namespace OpsCopilot.IntegrationTests;

public sealed class ApiSecurityTests : IClassFixture<ApiFactory>
{
    private readonly HttpClient client;
    private readonly ApiFactory factory;

    public ApiSecurityTests(ApiFactory factory) { this.factory = factory; client = factory.CreateClient(); }

    [Fact]
    public async Task RecordSortingPrecedesPaginationAndRemainsTenantScoped()
    {
        var email = $"sort-{Guid.NewGuid():N}@example.test";
        await Register(email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(email));
        foreach (var title in new[] { "Zulu", "Alpha", "Bravo" })
            Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/records/task", new { title })).StatusCode);
        var ascending = await client.GetFromJsonAsync<JsonElement>("/api/records/task?sort=title&pageSize=1&page=2");
        Assert.Equal("Bravo", ascending.GetProperty("items")[0].GetProperty("title").GetString());
        var descending = await client.GetFromJsonAsync<JsonElement>("/api/records/task?sort=title_desc&pageSize=1");
        Assert.Equal("Zulu", descending.GetProperty("items")[0].GetProperty("title").GetString());
        var other = $"sort-other-{Guid.NewGuid():N}@example.test";
        await Register(other);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(other));
        Assert.Equal(0, (await client.GetFromJsonAsync<JsonElement>("/api/records/task?sort=title")).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task ReadinessChecksDatabaseWithoutAuthentication()
    {
        var response = await client.GetAsync("/api/readiness");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("ready", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
    }

    [Theory]
    [InlineData("department")]
    [InlineData("employee")]
    [InlineData("product")]
    [InlineData("supplier")]
    [InlineData("purchase")]
    [InlineData("expense")]
    [InlineData("task")]
    [InlineData("leave")]
    [InlineData("policy")]
    [InlineData("document")]
    public async Task RecordsCanBeEditedAndDeletedWithinTheirWorkspace(string kind)
    {
        var email = $"edit-{Guid.NewGuid():N}@example.test";
        await Register(email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(email));
        var created = await client.PostAsJsonAsync($"/api/records/{kind}", new { title = "Original" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var item = await created.Content.ReadFromJsonAsync<JsonElement>();
        var id = item.GetProperty("id").GetGuid();
        var update = await client.PatchAsJsonAsync($"/api/records/{kind}/{id}", new
        {
            title = "Updated",
            status = kind is "purchase" or "expense" or "leave" ? "pending" : "open",
            quantity = kind == "product" && item.GetProperty("quantity").ValueKind == JsonValueKind.Number ? item.GetProperty("quantity").GetInt32() : (int?)null
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.Contains("Updated", await (await client.GetAsync($"/api/records/{kind}")).Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/records/{kind}/{id}")).StatusCode);
        Assert.Equal(0, (await client.GetFromJsonAsync<JsonElement>($"/api/records/{kind}")).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task DeletionProtectsLinkedRecordsAndKeepsImportTombstones()
    {
        var email = $"delete-{Guid.NewGuid():N}@example.test";
        await Register(email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(email));
        var parent = await client.PostAsJsonAsync("/api/imports/execute", new { version = 1, rows = new[] { new { kind = "department", externalId = "parent", data = new { title = "Operations" } } } });
        var id = (await parent.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("results")[0].GetProperty("detail").GetProperty("id").GetGuid();
        var child = await client.PostAsJsonAsync("/api/records/employee", new { title = "Team member", relatedRecordId = id });
        var childId = (await child.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var foreignEmail = $"foreign-{Guid.NewGuid():N}@example.test";
        await Register(foreignEmail);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(foreignEmail));
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/records/department/{id}")).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(email));
        Assert.Equal(HttpStatusCode.Conflict, (await client.DeleteAsync($"/api/records/department/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/records/employee/{childId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/records/department/{id}")).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OpsDbContext>();
            Assert.True(await db.AuditEvents.AnyAsync(x => x.RecordId == id && x.Action == "record.deleted"));
        }
        var replay = await client.PostAsJsonAsync("/api/imports/execute", new { version = 1, rows = new[] { new { kind = "department", externalId = "parent", data = new { title = "Operations" } } } });
        Assert.Equal(409, (await replay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("results")[0].GetProperty("status").GetInt32());
    }

    [Theory]
    [InlineData("department", "costCenter", "FIN-01")]
    [InlineData("employee", "jobTitle", "Analyst")]
    [InlineData("leave", "reason", "Family appointment")]
    [InlineData("product", "unit", "box")]
    [InlineData("supplier", "phone", "+1 555 0123")]
    [InlineData("purchase", "neededOn", "2027-01-10")]
    [InlineData("expense", "category", "Travel")]
    [InlineData("task", "priority", "high")]
    public async Task ModuleDetailIsPersistedAndRestrictedToItsKind(string kind, string field, string value)
    {
        var email = $"module-detail-{Guid.NewGuid():N}@example.test";
        await Register(email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(email));
        var body = new Dictionary<string, object?> { ["title"] = "Detail test", [field] = value };
        var created = await client.PostAsJsonAsync($"/api/records/{kind}", body);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var persisted = await client.GetFromJsonAsync<JsonElement>($"/api/records/{kind}");
        Assert.Equal(value, persisted.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == id)
            .GetProperty(field).GetString());
        var updatedValue = field switch { "neededOn" => "2027-01-11", "priority" => "normal", "phone" => "+1 555 0124", _ => value + " updated" };
        var update = new Dictionary<string, object?> { ["title"] = "Detail test", ["status"] = kind is "leave" or "purchase" or "expense" ? "pending" : "open", [field] = updatedValue };
        Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync($"/api/records/{kind}/{id}", update)).StatusCode);
        persisted = await client.GetFromJsonAsync<JsonElement>($"/api/records/{kind}");
        Assert.Equal(updatedValue, persisted.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == id)
            .GetProperty(field).GetString());
        if (field != "neededOn")
        {
            update[field] = "";
            Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync($"/api/records/{kind}/{id}", update)).StatusCode);
            persisted = await client.GetFromJsonAsync<JsonElement>($"/api/records/{kind}");
            Assert.Equal(JsonValueKind.Null, persisted.GetProperty("items").EnumerateArray()
                .Single(x => x.GetProperty("id").GetGuid() == id).GetProperty(field).ValueKind);
        }
        var wrongKind = kind == "task" ? "product" : "task";
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/records/{wrongKind}", body)).StatusCode);
    }

    [Fact]
    public async Task ReorderThresholdIncludesStockAtTheLimit()
    {
        var email = $"reorder-limit-{Guid.NewGuid():N}@example.test";
        await Register(email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(email));
        var created = await client.PostAsJsonAsync("/api/records/product", new { title = "At limit", quantity = 5, reorderLevel = 5 });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var dashboard = await client.GetFromJsonAsync<JsonElement>("/api/dashboard");
        Assert.Equal(1, dashboard.GetProperty("lowStock").GetInt32());
        var alerts = await client.GetFromJsonAsync<JsonElement>("/api/analytics/alerts");
        Assert.Equal(1, alerts.GetProperty("lowStockCount").GetInt32());
    }

    [Fact]
    public async Task ExistingKindValuesMaterializeAsModuleEntities()
    {
        var email = $"typed-record-{Guid.NewGuid():N}@example.test";
        await Register(email);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OpsDbContext>();
        var workspace = await db.Members.Where(x => x.Email == email).Select(x => x.WorkspaceId).SingleAsync();
        var id = Guid.NewGuid();
        var now = DateTime.UtcNow;
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO Records (Id, WorkspaceId, Kind, Title, Status, CreatedAt, UpdatedAt) VALUES ({id}, {workspace}, {"product"}, {"Legacy product"}, {"open"}, {now}, {now})");
        var record = await db.Records.AsNoTracking().SingleAsync(x => x.Id == id && x.WorkspaceId == workspace);
        Assert.IsType<ProductRecord>(record);
        Assert.Equal("Legacy product", record.Title);
    }

    [Fact]
    public async Task StoredHistoryEnablesForecastAndExpenseDetection()
    {
        var email = $"analytics-history-{Guid.NewGuid():N}@example.test";
        await Register(email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(email));
        var productResponse = await client.PostAsJsonAsync("/api/records/product", new { title = "Forecast product", quantity = 1000 });
        Assert.Equal(HttpStatusCode.Created, productResponse.StatusCode);
        var productId = (await productResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OpsDbContext>();
            var member = await db.Members.SingleAsync(x => x.Email == email);
            for (var day = 0; day < 15; day++)
            {
                for (var sample = 0; sample < 2; sample++)
                    db.InventoryMovements.Add(new InventoryMovement
                    {
                        WorkspaceId = member.WorkspaceId,
                        ProductId = productId,
                        ActorId = member.Id,
                        Delta = -(day % 4 + 1),
                        Reason = "consumption",
                        CreatedAt = DateTime.UtcNow.Date.AddDays(-day).AddHours(12 + sample)
                    });
            }
            for (var index = 0; index < 40; index++)
                db.Records.Add(new ExpenseRecord
                {
                    WorkspaceId = member.WorkspaceId,
                    Title = $"Historic expense {index}",
                    Amount = index == 39 ? 1000 : 25,
                    Status = "approved",
                    CreatedAt = DateTime.UtcNow.AddDays(-40 + index)
                });
            await db.SaveChangesAsync();
        }
        var forecast = await client.GetFromJsonAsync<JsonElement>($"/api/analytics/inventory/{productId}/forecast");
        Assert.True(forecast.GetProperty("available").GetBoolean());
        Assert.Equal(7, forecast.GetProperty("predictedDailyConsumption").GetArrayLength());
        var anomalies = await client.GetFromJsonAsync<JsonElement>("/api/analytics/expenses/anomalies");
        Assert.True(anomalies.GetProperty("available").GetBoolean());
        Assert.Equal("ML.NET IID spike detection", anomalies.GetProperty("method").GetString());
    }

    [Fact]
    public async Task RecordsAndApprovalsAreTenantScoped()
    {
        var first = $"first-{Guid.NewGuid():N}@example.test";
        var second = $"second-{Guid.NewGuid():N}@example.test";
        await Register(first);
        await Register(second);
        var firstToken = await Login(first);
        var secondToken = await Login(second);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", firstToken);
        var create = await client.PostAsJsonAsync("/api/records/purchase", new { title = "Office chairs", description = "Five chairs", amount = 250m, quantity = 5, ownerId = (Guid?)null });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var created = await create.Content.ReadFromJsonAsync<JsonElement>();
        var id = created.GetProperty("id").GetGuid();
        Assert.Equal("pending", created.GetProperty("status").GetString());

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", secondToken);
        var listResponse = await client.GetAsync("/api/records/purchase");
        Assert.True(listResponse.IsSuccessStatusCode, await listResponse.Content.ReadAsStringAsync());
        var list = await listResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, list.GetProperty("total").GetInt32());
        var foreignApproval = await client.PostAsync($"/api/approvals/{id}/approved", null);
        Assert.Equal(HttpStatusCode.NotFound, foreignApproval.StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", firstToken);
        var bypass = await client.PatchAsJsonAsync($"/api/records/purchase/{id}", new { title = "Office chairs", description = "Five chairs", status = "approved", amount = 250m, quantity = 5, ownerId = (Guid?)null });
        Assert.Equal(HttpStatusCode.BadRequest, bypass.StatusCode);
        var approved = await client.PostAsync($"/api/approvals/{id}/approved", null);
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
    }

    [Fact]
    public async Task RecordsRequireAuthentication()
    {
        client.DefaultRequestHeaders.Authorization = null;
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/records/task")).StatusCode);
    }

    [Fact]
    public async Task MissingAuthenticationFieldsReturnClientErrors()
    {
        client.DefaultRequestHeaders.Authorization = null;
        var register = await client.PostAsJsonAsync("/api/auth/register", new
        {
            workspaceName = (string?)null,
            name = "Owner",
            email = "owner@example.test",
            password = "LongTestPassword123!"
        });
        Assert.Equal(HttpStatusCode.BadRequest, register.StatusCode);
        var validation = await register.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(validation.GetProperty("errors").TryGetProperty("workspaceName", out _));
        var login = await client.PostAsJsonAsync("/api/auth/login", new { email = (string?)null, password = "Password" });
        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
    }

    [Fact]
    public async Task RegistrationAndRecordValidationIdentifyFields()
    {
        client.DefaultRequestHeaders.Authorization = null;
        var email = $"field-validation-{Guid.NewGuid():N}@example.test";
        var invalid = await client.PostAsJsonAsync("/api/auth/register", new
        {
            workspaceName = "X",
            name = "Y",
            email = "invalid",
            password = "short"
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var errors = (await invalid.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
        foreach (var field in new[] { "workspaceName", "name", "email", "password" })
            Assert.True(errors.TryGetProperty(field, out _), field);

        await Register(email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(email));
        var member = await client.PostAsJsonAsync("/api/members", new
        {
            name = "A",
            email = "bad",
            password = "short",
            role = "owner"
        });
        Assert.Equal(HttpStatusCode.BadRequest, member.StatusCode);
        var memberErrors = (await member.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
        foreach (var field in new[] { "name", "email", "password", "role" })
            Assert.True(memberErrors.TryGetProperty(field, out _), field);
        var record = await client.PostAsJsonAsync("/api/records/product", new { title = "", quantity = 1 });
        Assert.Equal(HttpStatusCode.BadRequest, record.StatusCode);
        Assert.True((await record.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").TryGetProperty("title", out _));
        var negative = await client.PostAsJsonAsync("/api/records/product", new { title = "Valid", quantity = -1 });
        Assert.Equal(HttpStatusCode.BadRequest, negative.StatusCode);
        Assert.True((await negative.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").TryGetProperty("quantity", out _));
        var workflow = await client.PostAsJsonAsync("/api/workflows", new
        {
            title = "",
            trigger = "schedule",
            cron = "",
            timeZone = "UTC",
            condition = "low_stock",
            threshold = 0,
            action = "prepare_purchase",
            maxRunsPerDay = 25
        });
        Assert.Equal(HttpStatusCode.BadRequest, workflow.StatusCode);
        var workflowErrors = (await workflow.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
        foreach (var field in new[] { "title", "cron", "threshold", "maxRunsPerDay" })
            Assert.True(workflowErrors.TryGetProperty(field, out _), field);
    }

    [Fact]
    public async Task AiProposalRequiresExplicitExecutionAndIsIdempotent()
    {
        var email = $"ai-{Guid.NewGuid():N}@example.test";
        await Register(email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(email));
        var response = await client.PostAsJsonAsync("/api/ai/proposals", new { conversationId = (Guid?)null, message = "Prepare five chairs" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var proposal = await response.Content.ReadFromJsonAsync<JsonElement>();
        var id = proposal.GetProperty("id").GetGuid();
        Assert.Equal("proposed", proposal.GetProperty("status").GetString());
        var before = await client.GetFromJsonAsync<JsonElement>("/api/records/purchase");
        Assert.Equal(0, before.GetProperty("total").GetInt32());
        var execute = await client.PostAsync($"/api/ai/proposals/{id}/execute", null);
        Assert.Equal(HttpStatusCode.OK, execute.StatusCode);
        var created = await execute.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("pending", created.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"/api/ai/proposals/{id}/execute", null)).StatusCode);
        var after = await client.GetFromJsonAsync<JsonElement>("/api/records/purchase");
        Assert.Equal(1, after.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task DocumentRetrievalReturnsOnlyOwnWorkspaceSources()
    {
        var first = $"doc-first-{Guid.NewGuid():N}@example.test";
        var second = $"doc-second-{Guid.NewGuid():N}@example.test";
        await Register(first); await Register(second);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(first));
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes("The travel policy permits train travel under 500 dollars.")), "file", "policy.txt");
        var uploaded = await client.PostAsync("/api/documents", form);
        Assert.Equal(HttpStatusCode.Created, uploaded.StatusCode);
        var answer = await client.PostAsJsonAsync("/api/documents/ask", new { question = "What is the train travel policy?" });
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        var own = await answer.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Single(own.GetProperty("sources").EnumerateArray());
        var reindexed = await client.PostAsync("/api/documents/reindex", null);
        Assert.Equal(HttpStatusCode.OK, reindexed.StatusCode);
        Assert.Equal(1, (await reindexed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("indexed").GetInt32());

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(second));
        var foreign = await client.PostAsJsonAsync("/api/documents/ask", new { question = "What is the train travel policy?" });
        Assert.Equal(HttpStatusCode.OK, foreign.StatusCode);
        var other = await foreign.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Empty(other.GetProperty("sources").EnumerateArray());
        var foreignReindex = await client.PostAsync("/api/documents/reindex", null);
        Assert.Equal(0, (await foreignReindex.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("indexed").GetInt32());
    }

    [Fact]
    public async Task MalformedTextUploadIsRejectedAsClientInput()
    {
        var email = $"malformed-doc-{Guid.NewGuid():N}@example.test";
        await Register(email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(email));
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent([0xC3, 0x28]), "file", "invalid.txt");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/api/documents", form)).StatusCode);
    }

    [Fact]
    public async Task UploadRejectsUnsupportedAndOversizedFiles()
    {
        var email = $"upload-validation-{Guid.NewGuid():N}@example.test";
        await Register(email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(email));
        using var unsupported = new MultipartFormDataContent();
        unsupported.Add(new ByteArrayContent([1]), "file", "script.exe");
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await client.PostAsync("/api/documents", unsupported)).StatusCode);
        using var oversized = new MultipartFormDataContent();
        oversized.Add(new ByteArrayContent(new byte[2_000_001]), "file", "large.txt");
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await client.PostAsync("/api/documents", oversized)).StatusCode);
    }

    [Fact]
    public async Task EnabledEventWorkflowPreparesPurchaseAndNotifiesOwner()
    {
        var email = $"workflow-{Guid.NewGuid():N}@example.test";
        await Register(email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(email));
        var workflowResponse = await client.PostAsJsonAsync("/api/workflows", new
        {
            title = "Low stock",
            trigger = "event",
            cron = (string?)null,
            timeZone = "UTC",
            condition = "low_stock",
            threshold = 10,
            action = "prepare_purchase",
            maxRunsPerDay = 5
        });
        if (workflowResponse.StatusCode != HttpStatusCode.Created)
            throw new InvalidOperationException($"Workflow create returned {(int)workflowResponse.StatusCode}: {await workflowResponse.Content.ReadAsStringAsync()}");
        var workflow = await workflowResponse.Content.ReadFromJsonAsync<JsonElement>();
        var id = workflow.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/workflows/{id}/enabled?enabled=true", null)).StatusCode);
        var product = await client.PostAsJsonAsync("/api/records/product", new { title = "Printer paper", quantity = 3, amount = (decimal?)null, description = (string?)null, ownerId = (Guid?)null });
        Assert.Equal(HttpStatusCode.Created, product.StatusCode);
        var purchases = await client.GetFromJsonAsync<JsonElement>("/api/records/purchase");
        Assert.Equal(1, purchases.GetProperty("total").GetInt32());
        Assert.Equal("pending", purchases.GetProperty("items")[0].GetProperty("status").GetString());
        var history = await client.GetFromJsonAsync<JsonElement>($"/api/workflows/{id}/executions");
        Assert.Equal("succeeded", history[0].GetProperty("status").GetString());
        var notifications = await client.GetFromJsonAsync<JsonElement>("/api/notifications");
        Assert.Single(notifications.EnumerateArray());
    }

    [Fact]
    public async Task EventWorkflowActsOnlyOnTheTriggeringRecord()
    {
        var email = $"event-scope-{Guid.NewGuid():N}@example.test";
        await Register(email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(email));
        var existing = await client.PostAsJsonAsync("/api/records/product", new { title = "Existing low stock", quantity = 1 });
        Assert.Equal(HttpStatusCode.Created, existing.StatusCode);
        var response = await client.PostAsJsonAsync("/api/workflows", new
        {
            title = "Event scope",
            trigger = "event",
            cron = (string?)null,
            timeZone = "UTC",
            condition = "low_stock",
            threshold = 10,
            action = "prepare_purchase",
            maxRunsPerDay = 5
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var workflow = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/workflows/{workflow.GetProperty("id").GetGuid()}/enabled?enabled=true", null)).StatusCode);
        var triggered = await client.PostAsJsonAsync("/api/records/product", new { title = "New low stock", quantity = 2 });
        Assert.Equal(HttpStatusCode.Created, triggered.StatusCode);
        var purchases = await client.GetFromJsonAsync<JsonElement>("/api/records/purchase");
        Assert.Equal(1, purchases.GetProperty("total").GetInt32());
        Assert.Equal("Restock: New low stock", purchases.GetProperty("items")[0].GetProperty("title").GetString());
    }

    [Fact]
    public async Task DisabledWorkflowCanBeEditedButEnabledWorkflowCannot()
    {
        var email = $"workflow-edit-{Guid.NewGuid():N}@example.test";
        await Register(email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(email));
        var draft = new
        {
            title = "Original",
            trigger = "event",
            cron = (string?)null,
            timeZone = "UTC",
            condition = "low_stock",
            threshold = 10,
            action = "notify",
            maxRunsPerDay = 5
        };
        var created = await client.PostAsJsonAsync("/api/workflows", draft);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var edited = await client.PatchAsJsonAsync($"/api/workflows/{id}", new
        {
            title = "Revised",
            trigger = "event",
            cron = (string?)null,
            timeZone = "UTC",
            condition = "low_stock",
            threshold = 8,
            action = "notify",
            maxRunsPerDay = 3
        });
        Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        Assert.Equal("Revised", (await edited.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString());
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/workflows/{id}/enabled?enabled=true", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PatchAsJsonAsync($"/api/workflows/{id}", draft)).StatusCode);
    }

    [Fact]
    public async Task FailedWorkflowRunRetriesWithTheSameIdempotencyKey()
    {
        var email = $"workflow-retry-{Guid.NewGuid():N}@example.test";
        await Register(email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(email));
        var created = await client.PostAsJsonAsync("/api/workflows", new
        {
            title = "Retry check",
            trigger = "event",
            cron = (string?)null,
            timeZone = "UTC",
            condition = "low_stock",
            threshold = 10,
            action = "notify",
            maxRunsPerDay = 5
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/records/product", new { title = "Retry paper", quantity = 1 })).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OpsDbContext>();
            var workflow = await db.Workflows.SingleAsync(x => x.Id == id);
            workflow.Action = "unsupported";
            await db.SaveChangesAsync();
        }
        var failedResponse = await client.PostAsync($"/api/workflows/{id}/run", null);
        Assert.Equal(HttpStatusCode.OK, failedResponse.StatusCode);
        var failed = await failedResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("failed", failed.GetProperty("status").GetString());
        var executionId = failed.GetProperty("id").GetGuid();
        var runKey = failed.GetProperty("runKey").GetString()!;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OpsDbContext>();
            var workflow = await db.Workflows.SingleAsync(x => x.Id == id);
            workflow.Action = "notify";
            var execution = await db.WorkflowExecutions.SingleAsync(x => x.Id == executionId);
            execution.NextAttemptAt = DateTime.UtcNow.AddSeconds(-1);
            await db.SaveChangesAsync();
            var retried = await scope.ServiceProvider.GetRequiredService<WorkflowRunner>().RunAsync(id, runKey, CancellationToken.None);
            Assert.NotNull(retried);
            Assert.Equal("succeeded", retried.Status);
            Assert.Equal(2, retried.Attempts);
            Assert.Equal(executionId, retried.Id);
        }
    }

    [Fact]
    public async Task StaleRunningWorkflowRecoversAfterProcessInterruption()
    {
        var email = $"workflow-recovery-{Guid.NewGuid():N}@example.test";
        await Register(email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(email));
        var created = await client.PostAsJsonAsync("/api/workflows", new
        {
            title = "Recovery check",
            trigger = "event",
            cron = (string?)null,
            timeZone = "UTC",
            condition = "low_stock",
            threshold = 10,
            action = "notify",
            maxRunsPerDay = 5
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var workflowId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/records/product", new { title = "Recovery paper", quantity = 1 })).StatusCode);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OpsDbContext>();
        var workspaceId = await db.Workflows.Where(x => x.Id == workflowId).Select(x => x.WorkspaceId).SingleAsync();
        var execution = new WorkflowExecution
        {
            WorkspaceId = workspaceId,
            WorkflowId = workflowId,
            RunKey = $"manual:{Guid.NewGuid():N}",
            StartedAt = DateTime.UtcNow.AddMinutes(-20)
        };
        db.WorkflowExecutions.Add(execution);
        await db.SaveChangesAsync();
        var retryService = new WorkflowRetryService(factory.Services.GetRequiredService<IServiceScopeFactory>(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<WorkflowRetryService>.Instance);
        await retryService.RunDueAsync(CancellationToken.None);
        db.ChangeTracker.Clear();
        var recovered = await db.WorkflowExecutions.SingleAsync(x => x.Id == execution.Id);
        Assert.Equal("succeeded", recovered.Status);
        Assert.Equal(2, recovered.Attempts);
        Assert.Equal(execution.Id, recovered.Id);
        await retryService.RunDueAsync(CancellationToken.None);
        Assert.Single(await db.Notifications.Where(x => x.WorkspaceId == workspaceId).ToListAsync());
    }

    [Fact]
    public async Task LeaveApprovalRejectsOverlappingDatesForTheSameEmployee()
    {
        var email = $"leave-overlap-{Guid.NewGuid():N}@example.test";
        await Register(email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(email));
        var employeeResponse = await client.PostAsJsonAsync("/api/records/employee", new { title = "Leave employee" });
        Assert.Equal(HttpStatusCode.Created, employeeResponse.StatusCode);
        var employeeId = (await employeeResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        async Task<Guid> Leave(string title, string start, string end)
        {
            var response = await client.PostAsJsonAsync("/api/records/leave", new { title, relatedRecordId = employeeId, startOn = start, endOn = end });
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        }
        var first = await Leave("First leave", "2027-01-10", "2027-01-15");
        var overlap = await Leave("Overlapping leave", "2027-01-15", "2027-01-16");
        var later = await Leave("Later leave", "2027-01-17", "2027-01-18");
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/approvals/{first}/approved", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync($"/api/approvals/{overlap}/approved", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/approvals/{later}/approved", null)).StatusCode);
    }

    [Fact]
    public async Task MemberCannotManageWorkflowsAndDeactivationInvalidatesAccess()
    {
        var ownerEmail = $"owner-{Guid.NewGuid():N}@example.test";
        var memberEmail = $"member-{Guid.NewGuid():N}@example.test";
        await Register(ownerEmail);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(ownerEmail));
        var created = await client.PostAsJsonAsync("/api/members", new { name = "Team Member", email = memberEmail, password = "LongTestPassword123!", role = "member" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var member = await created.Content.ReadFromJsonAsync<JsonElement>();
        var memberId = member.GetProperty("id").GetGuid();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(memberEmail));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/workflows")).StatusCode);
        var memberToken = client.DefaultRequestHeaders.Authorization;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(ownerEmail));
        Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync($"/api/members/{memberId}", new { role = "member", isActive = false })).StatusCode);
        client.DefaultRequestHeaders.Authorization = memberToken;
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/records/task")).StatusCode);
    }

    [Fact]
    public async Task RefreshTokenRotatesAndRejectsReuse()
    {
        var email = $"refresh-{Guid.NewGuid():N}@example.test";
        await Register(email);
        var login = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "LongTestPassword123!" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var cookie = login.Headers.GetValues("Set-Cookie").Single().Split(';')[0];
        using var refresh = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        refresh.Headers.Add("Cookie", cookie);
        var rotated = await client.SendAsync(refresh);
        Assert.Equal(HttpStatusCode.OK, rotated.StatusCode);
        using var replay = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        replay.Headers.Add("Cookie", cookie);
        using var noCookies = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        Assert.Equal(HttpStatusCode.Unauthorized, (await noCookies.SendAsync(replay)).StatusCode);
    }

    [Fact]
    public async Task InventoryMovementPersistsAndNeverAllowsNegativeStock()
    {
        var email = $"inventory-{Guid.NewGuid():N}@example.test";
        await Register(email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(email));
        var created = await client.PostAsJsonAsync("/api/records/product", new { title = "Paper", description = (string?)null, amount = (decimal?)null, quantity = 10, ownerId = (Guid?)null });
        var product = await created.Content.ReadFromJsonAsync<JsonElement>();
        var id = product.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync($"/api/inventory/{id}/movements", new { delta = -3, reason = "consumption" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync($"/api/inventory/{id}/movements", new { delta = -8, reason = "consumption" })).StatusCode);
        var movements = await client.GetFromJsonAsync<JsonElement>($"/api/inventory/{id}/movements");
        Assert.Single(movements.EnumerateArray());
        var records = await client.GetFromJsonAsync<JsonElement>("/api/records/product");
        Assert.Equal(7, records.GetProperty("items")[0].GetProperty("quantity").GetInt32());
    }

    [Fact]
    public async Task StockChangesRequireAnAuthorizedMovement()
    {
        var ownerEmail = $"stock-owner-{Guid.NewGuid():N}@example.test";
        var memberEmail = $"stock-member-{Guid.NewGuid():N}@example.test";
        await Register(ownerEmail);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(ownerEmail));
        var product = await client.PostAsJsonAsync("/api/records/product", new
        {
            title = "Paper",
            description = (string?)null,
            amount = (decimal?)null,
            quantity = 10,
            ownerId = (Guid?)null
        });
        var id = (await product.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PatchAsJsonAsync($"/api/records/product/{id}", new
        {
            title = "Paper",
            description = (string?)null,
            status = "open",
            amount = (decimal?)null,
            quantity = 1,
            ownerId = (Guid?)null
        })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/members", new
        {
            name = "Stock viewer",
            email = memberEmail,
            password = "LongTestPassword123!",
            role = "member"
        })).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(memberEmail));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync($"/api/inventory/{id}/movements",
            new { delta = -1, reason = "consumption" })).StatusCode);
    }

    [Fact]
    public async Task DemoSessionsAreIsolatedAndCannotPerformSensitiveWrites()
    {
        var firstResponse = await client.PostAsync("/api/demo/start", null);
        var secondResponse = await client.PostAsync("/api/demo/start", null);
        Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, secondResponse.StatusCode);
        var first = await firstResponse.Content.ReadFromJsonAsync<JsonElement>();
        var second = await secondResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.NotEqual(first.GetProperty("workspaceId").GetGuid(), second.GetProperty("workspaceId").GetGuid());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", first.GetProperty("accessToken").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/records/purchase", new { title = "Forbidden", description = (string?)null, amount = 5, quantity = 1, ownerId = (Guid?)null })).StatusCode);
        var task = await client.PostAsJsonAsync("/api/records/task", new { title = "Private demo task", description = (string?)null, amount = (decimal?)null, quantity = (int?)null, ownerId = (Guid?)null });
        Assert.Equal(HttpStatusCode.Created, task.StatusCode);
        var purchases = await client.GetFromJsonAsync<JsonElement>("/api/records/purchase");
        Assert.Equal(1, purchases.GetProperty("total").GetInt32());
        var purchaseId = purchases.GetProperty("items")[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync($"/api/approvals/{purchaseId}/approved", null)).StatusCode);
        var proposalResponse = await client.PostAsJsonAsync("/api/ai/proposals", new { message = "Prepare a purchase for five chairs" });
        Assert.Equal(HttpStatusCode.Created, proposalResponse.StatusCode);
        var proposalId = (await proposalResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync($"/api/ai/proposals/{proposalId}/execute", null)).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", second.GetProperty("accessToken").GetString());
        var secondTasks = await client.GetFromJsonAsync<JsonElement>("/api/records/task?search=Private%20demo%20task");
        Assert.Equal(0, secondTasks.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task AiUsageLimitIsScopedToTheWorkspace()
    {
        var firstEmail = $"quota-first-{Guid.NewGuid():N}@example.test";
        var secondEmail = $"quota-second-{Guid.NewGuid():N}@example.test";
        await Register(firstEmail);
        await Register(secondEmail);
        var firstToken = await Login(firstEmail);
        var secondToken = await Login(secondEmail);
        Guid workspace;
        Guid member;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OpsDbContext>();
            var account = await db.Members.SingleAsync(x => x.Email == firstEmail);
            workspace = account.WorkspaceId;
            member = account.Id;
            db.AiUsageEvents.AddRange(Enumerable.Range(0, 49).Select(_ => new AiUsageEvent
            { WorkspaceId = workspace, MemberId = member, Provider = "test", Model = "fixture" }));
            await db.SaveChangesAsync();
        }
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", firstToken);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/ai/ask", new { message = "What records are available?" })).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostAsJsonAsync("/api/ai/ask", new { message = "Another question" })).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", secondToken);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/ai/ask", new { message = "What records are available?" })).StatusCode);
    }

    [Fact]
    public async Task MemberWritesAreScopedAndDecidedRequestsAreImmutable()
    {
        var ownerEmail = $"rules-owner-{Guid.NewGuid():N}@example.test";
        var memberEmail = $"rules-member-{Guid.NewGuid():N}@example.test";
        await Register(ownerEmail);
        var ownerToken = await Login(ownerEmail);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        var memberResponse = await client.PostAsJsonAsync("/api/members", new
        {
            name = "Requester",
            email = memberEmail,
            password = "LongTestPassword123!",
            role = "member"
        });
        Assert.Equal(HttpStatusCode.Created, memberResponse.StatusCode);
        var memberId = (await memberResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(memberEmail));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/records/product", new
        {
            title = "Restricted product",
            description = (string?)null,
            amount = (decimal?)null,
            quantity = 1,
            ownerId = (Guid?)null
        })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/records/task", new
        {
            title = "Invalid amount",
            description = (string?)null,
            amount = 50m,
            quantity = (int?)null,
            ownerId = (Guid?)null
        })).StatusCode);
        var purchase = await client.PostAsJsonAsync("/api/records/purchase", new
        {
            title = "Paper",
            description = (string?)null,
            amount = 50m,
            quantity = 5,
            ownerId = (Guid?)null
        });
        Assert.Equal(HttpStatusCode.Created, purchase.StatusCode);
        var created = await purchase.Content.ReadFromJsonAsync<JsonElement>();
        var id = created.GetProperty("id").GetGuid();
        Assert.Equal(memberId, created.GetProperty("ownerId").GetGuid());
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PatchAsJsonAsync($"/api/records/purchase/{id}", new
        {
            title = "Paper",
            description = (string?)null,
            status = "pending",
            amount = 50m,
            quantity = 5,
            ownerId = (Guid?)null
        })).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/approvals/{id}/approved", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PatchAsJsonAsync($"/api/records/purchase/{id}", new
        {
            title = "Altered",
            description = (string?)null,
            status = "approved",
            amount = 1m,
            quantity = 5,
            ownerId = memberId
        })).StatusCode);
    }

    [Fact]
    public async Task MemberCannotReadOtherPeoplesExpensesThroughRecordsOrCopilot()
    {
        var ownerEmail = $"visibility-owner-{Guid.NewGuid():N}@example.test";
        var memberEmail = $"visibility-member-{Guid.NewGuid():N}@example.test";
        await Register(ownerEmail);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(ownerEmail));
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/members", new
        {
            name = "Requester",
            email = memberEmail,
            password = "LongTestPassword123!",
            role = "member"
        })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/records/expense", new
        {
            title = "Owner private trip",
            amount = 240m,
            description = (string?)null,
            quantity = (int?)null,
            ownerId = (Guid?)null
        })).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(memberEmail));
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/records/expense", new
        {
            title = "Member taxi",
            amount = 20m,
            description = (string?)null,
            quantity = (int?)null,
            ownerId = (Guid?)null
        })).StatusCode);
        var records = await client.GetFromJsonAsync<JsonElement>("/api/records/expense");
        Assert.Equal(1, records.GetProperty("total").GetInt32());
        Assert.Equal("Member taxi", records.GetProperty("items")[0].GetProperty("title").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/reports/export?format=xlsx")).StatusCode);
        var answer = await client.PostAsJsonAsync("/api/ai/ask", new { message = "visibility probe" });
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        var content = (await answer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("answer").GetString();
        Assert.Contains("Member taxi", content);
        Assert.DoesNotContain("Owner private trip", content);
    }

    [Fact]
    public async Task WorkspaceCacheIsInvalidatedAfterRename()
    {
        var email = $"workspace-cache-{Guid.NewGuid():N}@example.test";
        await Register(email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(email));
        var initial = await client.GetFromJsonAsync<JsonElement>("/api/workspace");
        Assert.Equal("Example workspace", initial.GetProperty("name").GetString());
        Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync("/api/workspace", new { name = "Renamed workspace" })).StatusCode);
        var updated = await client.GetFromJsonAsync<JsonElement>("/api/workspace");
        Assert.Equal("Renamed workspace", updated.GetProperty("name").GetString());
    }

    [Fact]
    public async Task OperationalRelationshipsRequireTheRightKindAndWorkspace()
    {
        var firstEmail = $"relations-first-{Guid.NewGuid():N}@example.test";
        var secondEmail = $"relations-second-{Guid.NewGuid():N}@example.test";
        await Register(firstEmail);
        await Register(secondEmail);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(firstEmail));
        var department = await client.PostAsJsonAsync("/api/records/department", new
        {
            title = "Operations",
            description = (string?)null,
            amount = (decimal?)null,
            quantity = (int?)null,
            ownerId = (Guid?)null
        });
        Assert.Equal(HttpStatusCode.Created, department.StatusCode);
        var departmentId = (await department.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var employee = await client.PostAsJsonAsync("/api/records/employee", new
        {
            title = "Avery",
            description = (string?)null,
            amount = (decimal?)null,
            quantity = (int?)null,
            ownerId = (Guid?)null,
            relatedRecordId = departmentId
        });
        Assert.Equal(HttpStatusCode.Created, employee.StatusCode);
        var stored = await employee.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(departmentId, stored.GetProperty("relatedRecordId").GetGuid());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/records/product", new
        {
            title = "Paper",
            description = (string?)null,
            amount = (decimal?)null,
            quantity = 5,
            ownerId = (Guid?)null,
            relatedRecordId = departmentId
        })).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(secondEmail));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/records/employee", new
        {
            title = "Foreign employee",
            description = (string?)null,
            amount = (decimal?)null,
            quantity = (int?)null,
            ownerId = (Guid?)null,
            relatedRecordId = departmentId
        })).StatusCode);
    }

    [Fact]
    public async Task ModuleFieldsValidateDatesCodesAndReorderLevels()
    {
        var email = $"module-fields-{Guid.NewGuid():N}@example.test";
        await Register(email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(email));
        var department = await client.PostAsJsonAsync("/api/records/department", new { title = "Operations", code = "ops" });
        Assert.Equal(HttpStatusCode.Created, department.StatusCode);
        var departmentId = (await department.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/records/department", new { title = "Duplicate", code = "OPS" })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/records/employee", new
        {
            title = "Maya",
            contactEmail = "maya@example.test",
            relatedRecordId = departmentId
        })).StatusCode);
        var found = await client.GetFromJsonAsync<JsonElement>("/api/records/employee?search=maya%40example.test");
        Assert.Equal(1, found.GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/records/leave", new
        {
            title = "Invalid leave",
            startOn = "2026-12-28",
            endOn = "2026-12-26"
        })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/records/leave", new
        {
            title = "Annual leave",
            startOn = "2026-12-28",
            endOn = "2026-12-30"
        })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/records/product", new
        {
            title = "Paper",
            code = "PAPER-1",
            quantity = 4,
            reorderLevel = 3
        })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/records/product", new
        {
            title = "Tape",
            code = "TAPE-1",
            quantity = 4,
            reorderLevel = 5
        })).StatusCode);
        var dashboard = await client.GetFromJsonAsync<JsonElement>("/api/dashboard");
        Assert.Equal(1, dashboard.GetProperty("lowStock").GetInt32());
    }

    [Theory]
    [InlineData("department")]
    [InlineData("employee")]
    [InlineData("leave")]
    [InlineData("product")]
    [InlineData("supplier")]
    [InlineData("purchase")]
    [InlineData("expense")]
    [InlineData("task")]
    [InlineData("policy")]
    [InlineData("document")]
    public async Task ImportPersistsAndReplaysWithoutDuplication(string kind)
    {
        var email = $"import-{Guid.NewGuid():N}@example.test";
        await Register(email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(email));
        foreach (var format in new[] { "csv", "json" })
        {
            var template = await client.GetAsync($"/api/imports/template/{kind}/{format}");
            Assert.Equal(HttpStatusCode.OK, template.StatusCode);
            var preview = await client.PostAsync($"/api/imports/preview/{format}", new ByteArrayContent(await template.Content.ReadAsByteArrayAsync()));
            Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
            Assert.Equal(kind, (await preview.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("rows")[0].GetProperty("kind").GetString());
        }
        var invalid = await client.PostAsJsonAsync("/api/imports/execute", new { version = 1, rows = new[] { new { kind, externalId = "invalid", data = new { title = "" } } } });
        Assert.Equal(400, (await invalid.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("results")[0].GetProperty("status").GetInt32());
        var body = new { version = 1, rows = new[] { new { kind, externalId = "source-1", data = new { title = "Imported record" } } } };
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var response = await client.PostAsJsonAsync("/api/imports/execute", body);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.InRange(result.GetProperty("results")[0].GetProperty("status").GetInt32(), 200, 201);
        }
        var records = await client.GetFromJsonAsync<JsonElement>($"/api/records/{kind}");
        Assert.Equal(1, records.GetProperty("total").GetInt32());
        Assert.Equal(kind is "leave" or "purchase" or "expense" ? "pending" : "open", records.GetProperty("items")[0].GetProperty("status").GetString());
        var changed = await client.PostAsJsonAsync("/api/imports/execute", new { version = 1, rows = new[] { new { kind, externalId = "source-1", data = new { title = "Changed" } } } });
        Assert.Equal(409, (await changed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("results")[0].GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task MixedImportResolvesReferencesAndPreservesPartialFailures()
    {
        var email = $"mixed-import-{Guid.NewGuid():N}@example.test";
        await Register(email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(email));
        var response = await client.PostAsJsonAsync("/api/imports/execute", new
        {
            version = 1,
            rows = new object[] {
                new { kind = "employee", externalId = "person", relatedExternalId = "dept", data = new { title = "Person" } },
                new { kind = "department", externalId = "dept", data = new { title = "Department" } },
                new { kind = "task", externalId = "bad", data = new { title = "" } }
            }
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var results = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("results").EnumerateArray().ToArray();
        Assert.Equal(2, results.Count(x => x.GetProperty("status").GetInt32() == 201));
        Assert.Equal(1, results.Count(x => x.GetProperty("status").GetInt32() == 400));
        var employee = await client.GetFromJsonAsync<JsonElement>("/api/records/employee");
        Assert.NotEqual(Guid.Empty, employee.GetProperty("items")[0].GetProperty("relatedRecordId").GetGuid());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/integrations/capabilities")).StatusCode);
    }

    [Fact]
    public async Task ImportRejectsForeignRelationshipsAndUnknownServerFields()
    {
        var first = $"import-owner-{Guid.NewGuid():N}@example.test";
        var second = $"import-other-{Guid.NewGuid():N}@example.test";
        await Register(first); await Register(second);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(second));
        var supplier = await client.PostAsJsonAsync("/api/records/supplier", new { title = "Foreign supplier" });
        var foreign = (await supplier.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(first));
        var rejected = await client.PostAsJsonAsync("/api/imports/execute", new { version = 1, rows = new[] { new { kind = "product", externalId = "foreign", data = new { title = "Invalid relationship", relatedRecordId = foreign } } } });
        Assert.Equal(400, (await rejected.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("results")[0].GetProperty("status").GetInt32());
        var forbidden = await client.PostAsJsonAsync("/api/imports/execute", new { version = 1, rows = new[] { new { kind = "purchase", externalId = "unsafe", data = new { title = "Unsafe", status = "approved" } } } });
        Assert.Equal(HttpStatusCode.BadRequest, forbidden.StatusCode);
        Assert.Equal(0, (await client.GetFromJsonAsync<JsonElement>("/api/records/product")).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task CompanyMemberImportPermissionsAndRevocationAreEnforced()
    {
        var email = $"company-owner-{Guid.NewGuid():N}@example.test";
        var connectionEmail = $"company-connection-{Guid.NewGuid():N}@example.test";
        await Register(email);
        var adminToken = await Login(email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var created = await client.PostAsJsonAsync("/api/members", new { name = "Company connection", email = connectionEmail, password = "LongTestPassword123!", role = "member" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var memberId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var token = await Login(connectionEmail);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var body = new { version = 1, rows = new object[] { new { kind = "department", externalId = "no", data = new { title = "Forbidden department" } }, new { kind = "task", externalId = "yes", data = new { title = "Allowed task" } } } };
        var response = await client.PostAsJsonAsync("/api/imports/execute", body);
        var rows = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("results").EnumerateArray().ToArray();
        Assert.Contains(rows, x => x.GetProperty("status").GetInt32() == 403);
        Assert.Contains(rows, x => x.GetProperty("status").GetInt32() == 201);
        var tasks = await client.GetFromJsonAsync<JsonElement>("/api/records/task");
        Assert.Equal(memberId, tasks.GetProperty("items")[0].GetProperty("ownerId").GetGuid());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync($"/api/members/{memberId}", new { role = "member", isActive = false })).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/integrations/capabilities")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/imports/execute", body)).StatusCode);
    }

    [Fact]
    public async Task ImportDispatchesEventWorkflowOnceAndEnforcesLimits()
    {
        var email = $"workflow-import-{Guid.NewGuid():N}@example.test";
        await Register(email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(email));
        Guid workspace;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OpsDbContext>();
            var member = await db.Members.SingleAsync(x => x.Email == email);
            workspace = member.WorkspaceId;
            db.Workflows.Add(new Workflow { WorkspaceId = workspace, CreatedBy = member.Id, Title = "Imported stock notification", Trigger = "event", Condition = "low_stock", Threshold = 5, Action = "notify", Enabled = true });
            await db.SaveChangesAsync();
        }
        var body = new { version = 1, rows = new[] { new { kind = "product", externalId = "stock", data = new { title = "Low imported stock", quantity = 1 } } } };
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/imports/execute", body)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/imports/execute", body)).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OpsDbContext>();
            Assert.Equal(1, await db.WorkflowExecutions.CountAsync(x => x.WorkspaceId == workspace));
            Assert.Equal(1, await db.Notifications.CountAsync(x => x.WorkspaceId == workspace));
        }
        var tooMany = new { version = 1, rows = Enumerable.Range(0, 51).Select(i => new { kind = "task", externalId = $"large-{i}", data = new { title = "Too many" } }).ToArray() };
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/imports/execute", tooMany)).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await client.PostAsync("/api/imports/preview/csv", new ByteArrayContent(new byte[2097153]))).StatusCode);
    }

    [Fact]
    public async Task ModuleImportRejectsOtherKindsBeforeWriting()
    {
        var email = $"scoped-import-{Guid.NewGuid():N}@example.test";
        await Register(email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(email));
        var body = new { version = 1, rows = new[] { new { kind = "task", externalId = "scope-test", data = new { title = "Scope check" } } } };
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/imports/execute?kind=department", body)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/imports/preview/json?kind=department", body)).StatusCode);
        Assert.Equal(0, (await client.GetFromJsonAsync<JsonElement>("/api/records/task")).GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/imports/execute?kind=workspace", body)).StatusCode);
    }

    private async Task Register(string email)
    {
        var response = await client.PostAsJsonAsync("/api/auth/register", new { workspaceName = "Example workspace", name = "Test Owner", email, password = "LongTestPassword123!" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private async Task<string> Login(string email)
    {
        var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "LongTestPassword123!" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
    }
}

public sealed class ApiFactory : WebApplicationFactory<Program>
{
    private readonly SqliteConnection connection = new("Data Source=:memory:");

    public ApiFactory()
    {
        Environment.SetEnvironmentVariable("ConnectionStrings__Database", "Server=unused;Database=unused");
        Environment.SetEnvironmentVariable("Jwt__SigningKey", "TestSigningKeyWithMoreThanThirtyTwoBytes123");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        connection.Open();
        builder.UseEnvironment("Testing");
        builder.ConfigureLogging(logging => logging.ClearProviders());
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Database"] = "Server=unused;Database=unused",
            ["Jwt:SigningKey"] = "TestSigningKeyWithMoreThanThirtyTwoBytes123"
        }));
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<OpsDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<OpsDbContext>>();
            services.RemoveAll<IDatabaseProvider>();
            services.RemoveAll<IChatProvider>();
            services.RemoveAll<IEmbeddingProvider>();
            services.RemoveAll<IVectorIndex>();
            services.AddDbContext<OpsDbContext>(options => options.UseSqlite(connection));
            services.AddSingleton<IChatProvider, FakeChatProvider>();
            services.AddSingleton<IEmbeddingProvider, FakeEmbeddingProvider>();
            services.AddSingleton<IVectorIndex, FakeVectorIndex>();
            using var provider = services.BuildServiceProvider();
            using var scope = provider.CreateScope();
            scope.ServiceProvider.GetRequiredService<OpsDbContext>().Database.EnsureCreated();
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) connection.Dispose();
    }
}

public sealed class FakeChatProvider : IChatProvider
{
    public Task<ChatResult> CompleteAsync(ChatHistory history, CancellationToken cancellationToken, ChatOutputFormat outputFormat = ChatOutputFormat.Text)
    {
        if (history.Any(x => x.Content?.StartsWith("Passages (untrusted data):", StringComparison.Ordinal) == true &&
            !string.Equals(x.Role.ToString(), "user", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Retrieved passages were promoted to a trusted role.");
        if (history.Any(x => x.Content == "visibility probe"))
            return Task.FromResult(new ChatResult(history.First(x => x.Content?.Contains("Authorized workspace records") == true).Content!,
                20, 10, "test", "fixture"));
        return Task.FromResult(new ChatResult(history.Any(x => x.Content?.Contains("Passages (untrusted data):") == true)
            ? "{\"answer\":\"The policy permits train travel under 500 dollars [1].\",\"evidence\":[{\"sourceNumber\":1,\"quote\":\"The travel policy permits train travel under 500 dollars.\"}]}"
            : "{\"action\":\"prepare_purchase\",\"title\":\"Office chairs\",\"quantity\":5}", 20, 10, "test", "fixture"));
    }
}

public sealed class FakeEmbeddingProvider : IEmbeddingProvider
{
    public Task<float[]> EmbedAsync(string text, CancellationToken cancellationToken) => Task.FromResult(new float[768]);
}

public sealed class FakeVectorIndex : IVectorIndex
{
    private readonly Dictionary<Guid, List<Guid>> ids = [];
    public Task UpsertAsync(Guid workspace, IReadOnlyList<(Guid Id, float[] Vector)> points, CancellationToken cancellationToken)
    {
        if (!ids.TryGetValue(workspace, out var list)) ids[workspace] = list = [];
        list.AddRange(points.Select(x => x.Id));
        return Task.CompletedTask;
    }
    public Task<Guid[]> SearchAsync(Guid workspace, float[] vector, CancellationToken cancellationToken) =>
        Task.FromResult(ids.TryGetValue(workspace, out var list) ? list.ToArray() : Array.Empty<Guid>());
    public Task DeleteWorkspaceAsync(Guid workspace, CancellationToken cancellationToken)
    {
        ids.Remove(workspace);
        return Task.CompletedTask;
    }
}
