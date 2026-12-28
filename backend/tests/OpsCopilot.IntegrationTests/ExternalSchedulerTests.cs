using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpsCopilot.Domain;
using OpsCopilot.Infrastructure;

namespace OpsCopilot.IntegrationTests;

public sealed class ExternalSchedulerTests
{
    [Fact]
    public async Task AuthenticatesTickAndDoesNotRepeatScheduledExecution()
    {
        using var baseFactory = new ApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Scheduling:Mode"] = "external",
                ["Scheduler:Key"] = "ThirtyTwoByteSchedulerKeyForTesting123"
            })));
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/internal/scheduler/tick", null)).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OpsDbContext>();
            var workspace = new Workspace { Name = "Scheduler test" };
            db.Workspaces.Add(workspace);
            db.Workflows.Add(new Workflow
            {
                WorkspaceId = workspace.Id,
                CreatedBy = Guid.NewGuid(),
                Title = "Daily inventory check",
                Trigger = "schedule",
                Cron = "0 0 0 * * ?",
                Condition = "low_stock",
                Action = "notify",
                Threshold = 10,
                Enabled = true,
                CreatedAt = DateTime.UtcNow.AddDays(-2)
            });
            await db.SaveChangesAsync();
        }
        client.DefaultRequestHeaders.Add("X-Ops-Scheduler-Key", "ThirtyTwoByteSchedulerKeyForTesting123");
        var first = await client.PostAsync("/internal/scheduler/tick", null);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var firstCount = (await first.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("scheduled").GetInt32();
        Assert.InRange(firstCount, 1, 2);
        var second = await client.PostAsync("/internal/scheduler/tick", null);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(0, (await second.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("scheduled").GetInt32());
        using var verification = factory.Services.CreateScope();
        Assert.Equal(firstCount, await verification.ServiceProvider.GetRequiredService<OpsDbContext>().WorkflowExecutions.CountAsync());
    }
}
