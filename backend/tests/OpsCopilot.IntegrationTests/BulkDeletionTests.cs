using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OpsCopilot.Api;
using OpsCopilot.Infrastructure;

namespace OpsCopilot.IntegrationTests;

public sealed class BulkDeletionTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory factory;
    private readonly HttpClient client;

    public BulkDeletionTests(ApiFactory factory)
    {
        this.factory = factory;
        client = factory.CreateClient();
    }

    private async Task<string> RegisterAndLogin()
    {
        var email = $"delete-{Guid.NewGuid():N}@example.test";
        var registered = await client.PostAsJsonAsync("/api/auth/register", new { workspaceName = "Deletion test", name = "Owner", email, password = "LongTestPassword123!" });
        Assert.Equal(HttpStatusCode.Created, registered.StatusCode);
        var login = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "LongTestPassword123!" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()!;
    }

    [Fact]
    public async Task ModuleDeletionRequiresConfirmationAndPreservesLinkedRecordsAndOtherTenants()
    {
        var firstToken = await RegisterAndLogin();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", firstToken);
        var department = await client.PostAsJsonAsync("/api/records/department", new { title = "Operations" });
        Assert.Equal(HttpStatusCode.Created, department.StatusCode);
        var id = (await department.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/records/employee", new { title = "Colleague", relatedRecordId = id })).StatusCode);
        var secondToken = await RegisterAndLogin();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", secondToken);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/records/department", new { title = "Other tenant" })).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", firstToken);
        var operationId = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/records/department/delete-all", new { phrase = "WRONG", operationId })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/records/department/delete-all", new { phrase = "DELETE DEPARTMENT", operationId })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/records/employee/delete-all", new { phrase = "DELETE EMPLOYEE", operationId = Guid.NewGuid() })).StatusCode);
        var deleted = await client.PostAsJsonAsync("/api/records/department/delete-all", new { phrase = "DELETE DEPARTMENT", operationId });
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        Assert.Equal(1, (await deleted.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("deleted").GetInt32());
        var replay = await client.PostAsJsonAsync("/api/records/department/delete-all", new { phrase = "DELETE DEPARTMENT", operationId });
        Assert.True((await replay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("alreadyCompleted").GetBoolean());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", secondToken);
        Assert.Equal(1, (await client.GetFromJsonAsync<JsonElement>("/api/records/department")).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task WorkspaceResetClearsOperationalDataButRetainsMembershipUsageAndAudit()
    {
        var token = await RegisterAndLogin();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var import = new { version = 1, rows = new[] { new { kind = "task", externalId = "reset-task", data = new { title = "Private task" } } } };
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/imports/execute", import)).StatusCode);
        var department = await client.PostAsJsonAsync("/api/records/department", new { title = "Parent" });
        var departmentId = (await department.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/records/employee", new { title = "Child", relatedRecordId = departmentId })).StatusCode);
        Guid workspaceId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OpsDbContext>();
            workspaceId = await db.Records.Where(x => x.Id == departmentId).Select(x => x.WorkspaceId).SingleAsync();
        }
        var vectors = factory.Services.GetRequiredService<IVectorIndex>();
        await vectors.UpsertAsync(workspaceId, [(Guid.NewGuid(), new float[768])], CancellationToken.None);
        var otherToken = await RegisterAndLogin();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherToken);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/records/task", new { title = "Retained task" })).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var operationId = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/workspace/reset-data", new { phrase = "WRONG", operationId })).StatusCode);
        var response = await client.PostAsJsonAsync("/api/workspace/reset-data", new { phrase = "DELETE WORKSPACE DATA", operationId });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(3, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("deleted").GetInt32());
        Assert.Empty(await vectors.SearchAsync(workspaceId, new float[768], CancellationToken.None));
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OpsDbContext>();
            Assert.Equal(0, await db.Records.CountAsync(x => x.WorkspaceId == workspaceId));
        }
        Assert.Equal(0, (await client.GetFromJsonAsync<JsonElement>("/api/records/task")).GetProperty("total").GetInt32());
        var reimport = await client.PostAsJsonAsync("/api/imports/execute", import);
        Assert.Equal(201, (await reimport.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("results")[0].GetProperty("status").GetInt32());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/workspace")).StatusCode);
        Assert.Contains("workspace.data.reset", await (await client.GetAsync("/api/audit")).Content.ReadAsStringAsync());
        var replay = await client.PostAsJsonAsync("/api/workspace/reset-data", new { phrase = "DELETE WORKSPACE DATA", operationId });
        Assert.True((await replay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("alreadyCompleted").GetBoolean());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherToken);
        Assert.Equal(1, (await client.GetFromJsonAsync<JsonElement>("/api/records/task")).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task MemberCannotUseBulkDeletion()
    {
        var owner = await RegisterAndLogin();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", owner);
        var email = $"delete-member-{Guid.NewGuid():N}@example.test";
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/members", new { name = "Member", email, password = "LongTestPassword123!", role = "member" })).StatusCode);
        var login = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "LongTestPassword123!" });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/records/task/delete-all", new { phrase = "DELETE TASK", operationId = Guid.NewGuid() })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/workspace/reset-data", new { phrase = "DELETE WORKSPACE DATA", operationId = Guid.NewGuid() })).StatusCode);
    }

    [Fact]
    public async Task ModuleBulkDeleteKeepsImportSourceIdsAsTombstones()
    {
        var token = await RegisterAndLogin();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var import = new { version = 1, rows = new[] { new { kind = "task", externalId = "bulk-tombstone", data = new { title = "Imported task" } } } };
        Assert.Equal(201, (await (await client.PostAsJsonAsync("/api/imports/execute", import)).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("results")[0].GetProperty("status").GetInt32());
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/records/task/delete-all", new { phrase = "DELETE TASK", operationId = Guid.NewGuid() })).StatusCode);
        var replay = await client.PostAsJsonAsync("/api/imports/execute", import);
        Assert.Equal(409, (await replay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("results")[0].GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task BulkDeletionRejectsDecidedRequestsAndInventoryHistory()
    {
        var token = await RegisterAndLogin();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var purchase = await client.PostAsJsonAsync("/api/records/purchase", new { title = "Approved request" });
        var purchaseId = (await purchase.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/approvals/{purchaseId}/approved", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/records/purchase/delete-all", new { phrase = "DELETE PURCHASE", operationId = Guid.NewGuid() })).StatusCode);
        var product = await client.PostAsJsonAsync("/api/records/product", new { title = "Stocked product", quantity = 5 });
        var productId = (await product.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync($"/api/inventory/{productId}/movements", new { delta = 2, reason = "restock" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/records/product/delete-all", new { phrase = "DELETE PRODUCT", operationId = Guid.NewGuid() })).StatusCode);
        Assert.Equal(1, (await client.GetFromJsonAsync<JsonElement>("/api/records/purchase")).GetProperty("total").GetInt32());
        Assert.Equal(1, (await client.GetFromJsonAsync<JsonElement>("/api/records/product")).GetProperty("total").GetInt32());
    }
}
