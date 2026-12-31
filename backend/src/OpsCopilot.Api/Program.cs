using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Cryptography;
using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using OpsCopilot.Application;
using OpsCopilot.Domain;
using OpsCopilot.Infrastructure;
using OpsCopilot.Api;
using Quartz;

var builder = WebApplication.CreateBuilder(args);
var connection = builder.Configuration.GetConnectionString("Database") ?? throw new InvalidOperationException("ConnectionStrings:Database is required.");
var signingKey = builder.Configuration["Jwt:SigningKey"];
if (string.IsNullOrWhiteSpace(signingKey) || Encoding.UTF8.GetByteCount(signingKey) < 32)
    throw new InvalidOperationException("Jwt:SigningKey must be at least 32 bytes.");
builder.Services.AddDbContext<OpsDbContext>(options => options.UseSqlServer(connection,
    sql => sql.EnableRetryOnFailure(maxRetryCount: 6, maxRetryDelay: TimeSpan.FromSeconds(10), errorNumbersToAdd: null)));
builder.Services.AddScoped<AiQuotaService>();
if (builder.Configuration["Cache:Redis"] is { Length: > 0 } redis)
    builder.Services.AddStackExchangeRedisCache(options => options.Configuration = redis);
else builder.Services.AddDistributedMemoryCache();
builder.Services.AddHttpClient<IChatProvider, ConfiguredChatProvider>(client => client.Timeout = TimeSpan.FromSeconds(120));
builder.Services.AddHttpClient<IEmbeddingProvider, ConfiguredEmbeddingProvider>(client => client.Timeout = TimeSpan.FromSeconds(90));
builder.Services.AddHttpClient<DocumentExtractor>(client => client.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddHttpClient<IVectorIndex, VectorIndex>((services, client) =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
    if (services.GetRequiredService<IConfiguration>()["Documents:QdrantApiKey"] is { Length: > 0 } key)
        client.DefaultRequestHeaders.Add("api-key", key);
});
builder.Services.AddSignalR();
builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(
    builder.Configuration["DataProtection:KeyPath"] ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".aspnet", "DataProtection-Keys")));
builder.Services.AddQuartz();
var externalScheduling = builder.Configuration["Scheduling:Mode"] == "external";
if (!externalScheduling) builder.Services.AddQuartzHostedService(options => options.WaitForJobsToComplete = true);
builder.Services.AddSingleton<WorkflowScheduler>();
builder.Services.AddScoped<WorkflowRunner>();
if (!externalScheduling) builder.Services.AddHostedService<WorkflowScheduleLoader>();
builder.Services.AddScoped<WorkflowRetryService>();
if (!externalScheduling) builder.Services.AddHostedService<WorkflowRetryService>();
builder.Services.AddScoped<ProactiveAlerts>();
if (!externalScheduling) builder.Services.AddHostedService<ProactiveAlertWorker>();
builder.Services.AddScoped<DemoCleanupWorker>();
if (!externalScheduling) builder.Services.AddHostedService<DemoCleanupWorker>();
builder.Services.AddScoped<IPasswordHasher<Member>, PasswordHasher<Member>>();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    options.MapInboundClaims = false; options.Events = new JwtBearerEvents
    {
        OnMessageReceived = context =>
        {
            if (context.HttpContext.Request.Path.StartsWithSegments("/hubs/notifications") &&
                context.Request.Query.TryGetValue("access_token", out var token)) context.Token = token;
            return Task.CompletedTask;
        },
        OnTokenValidated = async context =>
        {
            var memberId = context.Principal?.FindFirstValue(JwtRegisteredClaimNames.Sub);
            var workspaceId = context.Principal?.FindFirstValue("workspace");
            if (!Guid.TryParse(memberId, out var id) || !Guid.TryParse(workspaceId, out var workspace)) { context.Fail("Invalid claims."); return; }
            var db = context.HttpContext.RequestServices.GetRequiredService<OpsDbContext>();
            var current = await db.Members.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.WorkspaceId == workspace && x.IsActive);
            var activeWorkspace = await db.Workspaces.AsNoTracking().AnyAsync(x => x.Id == workspace && (!x.IsDemo || x.ExpiresAt > DateTime.UtcNow));
            if (current is null || !activeWorkspace || !context.Principal!.IsInRole(current.Role)) context.Fail("Member access changed.");
        }
    }; options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidIssuer = "OpsCopilot",
        ValidateAudience = true,
        ValidAudience = "OpsCopilot.Web",
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)),
        ValidateLifetime = true,
        ClockSkew = TimeSpan.FromSeconds(30)
    };
});
builder.Services.AddAuthorization();
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
    context.ProblemDetails.Extensions["traceId"] = context.HttpContext.TraceIdentifier);
var proxyKey = builder.Configuration["Proxy:Key"];
if (proxyKey is { Length: > 0 } && Encoding.UTF8.GetByteCount(proxyKey) < 32)
    throw new InvalidOperationException("Proxy:Key must contain at least 32 bytes.");
static string RateLimitClient(HttpContext context, string? trustedKey)
{
    if (!string.IsNullOrEmpty(trustedKey))
    {
        var supplied = Encoding.UTF8.GetBytes(context.Request.Headers["X-Ops-Proxy-Key"].ToString());
        var expected = Encoding.UTF8.GetBytes(trustedKey);
        if (supplied.Length == expected.Length && CryptographicOperations.FixedTimeEquals(supplied, expected) &&
            IPAddress.TryParse(context.Request.Headers["X-Ops-Client-IP"].ToString(), out var address))
            return address.ToString();
    }
    return context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
}
builder.Services.AddRateLimiter(options =>
{
    options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
        RateLimitClient(context, proxyKey), _ => new FixedWindowRateLimiterOptions
        { PermitLimit = builder.Environment.IsEnvironment("Testing") ? 1000 : 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy("demo", context => RateLimitPartition.GetFixedWindowLimiter(
        RateLimitClient(context, proxyKey), _ => new FixedWindowRateLimiterOptions
        { PermitLimit = builder.Environment.IsEnvironment("Testing") ? 1000 : 3, Window = TimeSpan.FromHours(1), QueueLimit = 0 }));
});
builder.Services.AddCors(options => options.AddPolicy("web", policy => policy.WithOrigins(builder.Configuration["Web:Origin"] ?? "http://localhost:4200").AllowAnyHeader().AllowAnyMethod().AllowCredentials()));
var app = builder.Build();
app.UseExceptionHandler(); app.UseCors("web"); app.UseRateLimiter(); app.UseAuthentication(); app.UseAuthorization();
if (app.Environment.IsDevelopment()) app.MapOpenApi();
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapExternalScheduler();
app.MapDemoEndpoints(signingKey);

app.MapPost("/api/auth/register", async (RegisterWorkspace input, OpsDbContext db, IPasswordHasher<Member> hasher, CancellationToken ct) =>
{
    var errors = InputValidation.Registration(input);
    if (errors.Count > 0) return Results.ValidationProblem(errors);
    var email = input.Email.Trim().ToLowerInvariant();
    if (await db.Members.AnyAsync(x => x.Email == email, ct)) return Results.Conflict(new { error = "Email already registered.", errors = new { email = new[] { "Email already registered." } } });
    var workspace = new Workspace { Name = input.WorkspaceName.Trim() };
    var member = new Member { WorkspaceId = workspace.Id, Name = input.Name.Trim(), Email = email, PasswordHash = "", Role = "admin" };
    member.PasswordHash = hasher.HashPassword(member, input.Password);
    db.Workspaces.Add(workspace); db.Members.Add(member); await db.SaveChangesAsync(ct);
    return Results.Created($"/api/workspaces/{workspace.Id}", new { workspace.Id, workspace.Name });
}).RequireRateLimiting("auth");
app.MapPost("/api/auth/login", async (Login input, HttpContext context, OpsDbContext db, IPasswordHasher<Member> hasher, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(input.Email) || string.IsNullOrWhiteSpace(input.Password)) return Results.Unauthorized();
    var member = await db.Members.SingleOrDefaultAsync(x => x.Email == input.Email.Trim().ToLowerInvariant(), ct);
    if (member is null || !member.IsActive || hasher.VerifyHashedPassword(member, member.PasswordHash, input.Password) == PasswordVerificationResult.Failed) return Results.Unauthorized();
    var refresh = AuthTokens.NewRefreshToken();
    db.RefreshTokens.Add(new RefreshToken { MemberId = member.Id, WorkspaceId = member.WorkspaceId, Hash = AuthTokens.Hash(refresh), ExpiresAt = DateTime.UtcNow.AddDays(7) });
    await db.SaveChangesAsync(ct);
    AuthTokens.SetCookie(context.Response, refresh, !app.Environment.IsDevelopment() && !app.Environment.IsEnvironment("Testing"));
    return Results.Ok(new { accessToken = AuthTokens.Access(member, signingKey), member.Name, member.Role, member.WorkspaceId });
}).RequireRateLimiting("auth");
app.MapPost("/api/auth/refresh", async (HttpContext context, OpsDbContext db, CancellationToken ct) =>
{
    if (!context.Request.Cookies.TryGetValue(AuthTokens.CookieName, out var token) || string.IsNullOrWhiteSpace(token)) return Results.Unauthorized();
    var hash = AuthTokens.Hash(token);
    var stored = await db.RefreshTokens.SingleOrDefaultAsync(x => x.Hash == hash, ct);
    if (stored is null || stored.ExpiresAt <= DateTime.UtcNow) return Results.Unauthorized();
    if (stored.RevokedAt is not null)
    {
        await db.RefreshTokens.Where(x => x.MemberId == stored.MemberId && x.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.RevokedAt, DateTime.UtcNow), ct);
        AuthTokens.ClearCookie(context.Response, !app.Environment.IsDevelopment() && !app.Environment.IsEnvironment("Testing"));
        return Results.Unauthorized();
    }
    var member = await db.Members.SingleOrDefaultAsync(x => x.Id == stored.MemberId && x.WorkspaceId == stored.WorkspaceId && x.IsActive, ct);
    if (member is null) return Results.Unauthorized();
    var replacement = AuthTokens.NewRefreshToken();
    var replacementHash = AuthTokens.Hash(replacement);
    var rotated = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
    {
        db.ChangeTracker.Clear();
        if (await db.RefreshTokens.AsNoTracking().AnyAsync(x => x.Hash == replacementHash && x.MemberId == member.Id, ct)) return true;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var claimed = await db.RefreshTokens.Where(x => x.Id == stored.Id && x.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.RevokedAt, DateTime.UtcNow).SetProperty(x => x.ReplacedByHash, replacementHash), ct);
        if (claimed == 0) return false;
        db.RefreshTokens.Add(new RefreshToken { MemberId = member.Id, WorkspaceId = member.WorkspaceId, Hash = replacementHash, ExpiresAt = DateTime.UtcNow.AddDays(7) });
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
        return true;
    });
    if (!rotated) return Results.Unauthorized();
    AuthTokens.SetCookie(context.Response, replacement, !app.Environment.IsDevelopment() && !app.Environment.IsEnvironment("Testing"));
    return Results.Ok(new { accessToken = AuthTokens.Access(member, signingKey), member.Name, member.Role, member.WorkspaceId });
}).RequireRateLimiting("auth");
app.MapPost("/api/auth/logout", async (HttpContext context, OpsDbContext db, CancellationToken ct) =>
{
    if (context.Request.Cookies.TryGetValue(AuthTokens.CookieName, out var token))
        await db.RefreshTokens.Where(x => x.Hash == AuthTokens.Hash(token) && x.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.RevokedAt, DateTime.UtcNow), ct);
    AuthTokens.ClearCookie(context.Response, !app.Environment.IsDevelopment() && !app.Environment.IsEnvironment("Testing"));
    return Results.NoContent();
}).RequireRateLimiting("auth");

var api = app.MapGroup("/api").RequireAuthorization();
api.MapGet("/records/{kind}", async (string kind, string? search, string? status, int? page, int? pageSize, ClaimsPrincipal user, OpsDbContext db, CancellationToken ct) =>
{
    if (!RecordKinds.Allowed.Contains(kind)) return Results.NotFound();
    var query = RecordVisibility.Query(db, user).Where(x => x.Kind == kind.ToLowerInvariant());
    if (!string.IsNullOrWhiteSpace(search)) query = query.Where(x => x.Title.Contains(search.Trim()) ||
        x.Code != null && x.Code.Contains(search.Trim()) || x.ContactEmail != null && x.ContactEmail.Contains(search.Trim()));
    if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => x.Status == status.Trim());
    var total = await query.CountAsync(ct); var size = Math.Clamp(pageSize ?? 20, 1, 100); var current = Math.Max(page ?? 1, 1);
    var items = await query.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Skip((current - 1) * size).Take(size).ToListAsync(ct);
    return Results.Ok(new { items, total, page = current, pageSize = size });
});
api.MapPost("/records/{kind}", async (string kind, CreateRecord input, ClaimsPrincipal user, OpsDbContext db, WorkflowRunner workflows, ILogger<Program> logger, CancellationToken ct) =>
{
    if (!RecordKinds.Allowed.Contains(kind)) return Results.NotFound();
    var role = user.FindFirstValue(ClaimTypes.Role) ?? "";
    if (!RecordKinds.CanCreate(kind.ToLowerInvariant(), role)) return Results.Forbid();
    if (RecordKinds.ValidateFields(kind.ToLowerInvariant(), input.Title, input.Description, input.Amount, input.Quantity) is { } createError)
        return Results.ValidationProblem(new Dictionary<string, string[]> { [createError.Field] = [createError.Message] });
    if (RecordKinds.ValidateModuleFields(kind.ToLowerInvariant(), input.Code, input.ContactEmail, input.StartOn,
        input.EndOn, input.DueOn, input.OccurredOn, input.ReorderLevel) is { } moduleError)
        return Results.ValidationProblem(new Dictionary<string, string[]> { [moduleError.Field] = [moduleError.Message] });
    if (RecordKinds.ValidateDetailFields(kind.ToLowerInvariant(), input.CostCenter, input.JobTitle, input.Reason,
        input.Unit, input.Phone, input.NeededOn, input.Category, input.Priority) is { } detailError)
        return Results.ValidationProblem(new Dictionary<string, string[]> { [detailError.Field] = [detailError.Message] });
    var workspace = Guid.Parse(user.FindFirstValue("workspace")!);
    var code = input.Code?.Trim().ToUpperInvariant();
    if (code is not null && await db.Records.AnyAsync(x => x.WorkspaceId == workspace && x.Kind == kind.ToLowerInvariant() && x.Code == code, ct))
        return Results.Conflict(new { errors = new { code = new[] { "Code already exists in this module." } } });
    if (input.OwnerId is Guid owner && !await db.Members.AnyAsync(x => x.Id == owner && x.WorkspaceId == workspace, ct))
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["ownerId"] = ["Owner must belong to this workspace."] });
    if (input.RelatedRecordId is Guid related &&
        (RecordKinds.RelatedKind(kind.ToLowerInvariant()) is not { } relatedKind ||
         !await db.Records.AnyAsync(x => x.Id == related && x.WorkspaceId == workspace && x.Kind == relatedKind, ct)))
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["relatedRecordId"] = ["Related record must belong to this workspace and module."] });
    var record = OperationalRecordFactory.Create(kind);
    record.WorkspaceId = workspace; record.Title = input.Title.Trim(); record.Description = input.Description;
    record.Amount = input.Amount; record.Quantity = input.Quantity; record.RelatedRecordId = input.RelatedRecordId;
    record.Code = code; record.ContactEmail = input.ContactEmail?.Trim().ToLowerInvariant(); record.StartOn = input.StartOn;
    record.EndOn = input.EndOn; record.DueOn = input.DueOn; record.OccurredOn = input.OccurredOn; record.ReorderLevel = input.ReorderLevel;
    RecordDetailsDto.From(kind, input).ApplyTo(record);
    record.OwnerId = role is "demo" or "member" ? Guid.Parse(user.FindFirstValue(JwtRegisteredClaimNames.Sub)!) : input.OwnerId;
    record.Status = RecordKinds.RequiresApproval(kind.ToLowerInvariant()) ? "pending" : "open";
    db.Records.Add(record); db.AuditEvents.Add(new AuditEvent { WorkspaceId = workspace, ActorId = Guid.Parse(user.FindFirstValue(JwtRegisteredClaimNames.Sub)!), Action = "record.created", RecordId = record.Id });
    await db.SaveChangesAsync(ct);
    try { await workflows.HandleRecordCreatedAsync(workspace, record.Kind, record.Id, ct); }
    catch (Exception error) when (error is not OperationCanceledException) { logger.LogError(error, "Record created but event workflow dispatch failed for {RecordId}", record.Id); }
    return Results.Created($"/api/records/{kind}/{record.Id}", record);
});
api.MapPatch("/records/{kind}/{id:guid}", async (string kind, Guid id, UpdateRecord input, ClaimsPrincipal user, OpsDbContext db, CancellationToken ct) =>
{
    if (!RecordKinds.Allowed.Contains(kind)) return Results.NotFound();
    var workspace = Guid.Parse(user.FindFirstValue("workspace")!);
    var record = await db.Records.SingleOrDefaultAsync(x => x.Id == id && x.WorkspaceId == workspace && x.Kind == kind.ToLowerInvariant(), ct);
    if (record is null) return Results.NotFound();
    var actor = Guid.Parse(user.FindFirstValue(JwtRegisteredClaimNames.Sub)!);
    var role = user.FindFirstValue(ClaimTypes.Role) ?? "";
    if (!RecordKinds.CanCreate(kind.ToLowerInvariant(), role)) return Results.Forbid();
    if (role is ("demo" or "member") && (record.OwnerId != actor || input.OwnerId != actor)) return Results.Forbid();
    if (RecordKinds.RequiresApproval(kind.ToLowerInvariant()) && record.Status != "pending")
        return Results.Conflict(new { error = "Decided requests cannot be edited." });
    if (kind.Equals("product", StringComparison.OrdinalIgnoreCase) && input.Quantity != record.Quantity)
        return Results.BadRequest(new { error = "Use an inventory movement to change stock quantity." });
    if (RecordKinds.ValidateFields(kind.ToLowerInvariant(), input.Title, input.Description, input.Amount, input.Quantity) is { } updateError)
        return Results.ValidationProblem(new Dictionary<string, string[]> { [updateError.Field] = [updateError.Message] });
    var code = input.Code is null ? record.Code : input.Code.Trim().ToUpperInvariant();
    var contactEmail = input.ContactEmail is null ? record.ContactEmail : input.ContactEmail.Trim().ToLowerInvariant();
    var startOn = input.StartOn ?? record.StartOn; var endOn = input.EndOn ?? record.EndOn;
    var dueOn = input.DueOn ?? record.DueOn; var occurredOn = input.OccurredOn ?? record.OccurredOn;
    var reorderLevel = input.ReorderLevel ?? record.ReorderLevel;
    if (RecordKinds.ValidateModuleFields(kind.ToLowerInvariant(), code, contactEmail, startOn,
        endOn, dueOn, occurredOn, reorderLevel) is { } moduleError)
        return Results.ValidationProblem(new Dictionary<string, string[]> { [moduleError.Field] = [moduleError.Message] });
    if (RecordKinds.ValidateDetailFields(kind.ToLowerInvariant(), input.CostCenter, input.JobTitle, input.Reason,
        input.Unit, input.Phone, input.NeededOn, input.Category, input.Priority) is { } detailError)
        return Results.ValidationProblem(new Dictionary<string, string[]> { [detailError.Field] = [detailError.Message] });
    if (code is not null && code != record.Code && await db.Records.AnyAsync(x => x.WorkspaceId == workspace && x.Kind == kind.ToLowerInvariant() && x.Code == code, ct))
        return Results.Conflict(new { errors = new { code = new[] { "Code already exists in this module." } } });
    if (input.OwnerId is Guid owner && !await db.Members.AnyAsync(x => x.Id == owner && x.WorkspaceId == workspace, ct))
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["ownerId"] = ["Owner must belong to this workspace."] });
    if (input.RelatedRecordId is Guid related &&
        (RecordKinds.RelatedKind(kind.ToLowerInvariant()) is not { } relatedKind ||
         !await db.Records.AnyAsync(x => x.Id == related && x.WorkspaceId == workspace && x.Kind == relatedKind, ct)))
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["relatedRecordId"] = ["Related record must belong to this workspace and module."] });
    if (input.Status != record.Status && (RecordKinds.RequiresApproval(kind.ToLowerInvariant()) || input.Status is "approved" or "rejected"))
        return Results.BadRequest(new { error = "Use the approval endpoint to change approval status." });
    if (!RecordKinds.CanSetStatus(kind.ToLowerInvariant(), record.Status, input.Status))
        return Results.BadRequest(new { error = "Invalid status for this module." });
    record.Title = input.Title.Trim(); record.Description = input.Description; record.Status = input.Status;
    record.Amount = input.Amount; record.Quantity = input.Quantity; record.OwnerId = input.OwnerId;
    record.RelatedRecordId = input.RelatedRecordId; record.UpdatedAt = DateTime.UtcNow;
    record.Code = code; record.ContactEmail = contactEmail; record.StartOn = startOn; record.EndOn = endOn;
    record.DueOn = dueOn; record.OccurredOn = occurredOn; record.ReorderLevel = reorderLevel;
    RecordDetailsDto.From(kind, input).ApplyTo(record);
    db.AuditEvents.Add(new AuditEvent { WorkspaceId = workspace, ActorId = Guid.Parse(user.FindFirstValue(JwtRegisteredClaimNames.Sub)!), Action = "record.updated", RecordId = id });
    await db.SaveChangesAsync(ct); return Results.Ok(record);
});
api.MapPost("/approvals/{id:guid}/{decision}", async (Guid id, string decision, ClaimsPrincipal user, OpsDbContext db, CancellationToken ct) =>
{
    if (!user.IsInRole("admin") && !user.IsInRole("manager")) return Results.Forbid();
    if (decision is not ("approved" or "rejected")) return Results.BadRequest(new { error = "Invalid decision." });
    var workspace = Guid.Parse(user.FindFirstValue("workspace")!);
    var auditId = Guid.NewGuid();
    return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
    {
        db.ChangeTracker.Clear();
        if (await db.AuditEvents.AsNoTracking().AnyAsync(x => x.Id == auditId && x.WorkspaceId == workspace, ct))
        {
            var committed = await db.Records.AsNoTracking().SingleAsync(x => x.Id == id && x.WorkspaceId == workspace, ct);
            return (IResult)Results.Ok(committed);
        }
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var record = await db.Records.SingleOrDefaultAsync(x => x.Id == id && x.WorkspaceId == workspace && x.Status == "pending" &&
            (x.Kind == "leave" || x.Kind == "purchase" || x.Kind == "expense"), ct);
        if (record is null) return Results.NotFound();
        if (decision == "approved" && record.Kind == "leave" && record.StartOn is not null && record.EndOn is not null &&
            (record.RelatedRecordId is not null || record.OwnerId is not null))
        {
            var overlaps = await db.Records.AnyAsync(x => x.Id != id && x.WorkspaceId == workspace && x.Kind == "leave" &&
                x.Status == "approved" && x.StartOn <= record.EndOn && x.EndOn >= record.StartOn &&
                (record.RelatedRecordId != null ? x.RelatedRecordId == record.RelatedRecordId : x.RelatedRecordId == null && x.OwnerId == record.OwnerId), ct);
            if (overlaps) return Results.Conflict(new { error = "An approved leave request already overlaps these dates." });
        }
        record.Status = decision; record.UpdatedAt = DateTime.UtcNow;
        db.AuditEvents.Add(new AuditEvent { Id = auditId, WorkspaceId = workspace, ActorId = Guid.Parse(user.FindFirstValue(JwtRegisteredClaimNames.Sub)!), Action = $"record.{decision}", RecordId = id });
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct); return Results.Ok(record);
    });
});
api.MapGet("/approvals", async (ClaimsPrincipal user, OpsDbContext db, CancellationToken ct) =>
{
    if (!user.IsInRole("admin") && !user.IsInRole("manager")) return Results.Forbid();
    var workspace = Guid.Parse(user.FindFirstValue("workspace")!);
    return Results.Ok(await db.Records.AsNoTracking().Where(x => x.WorkspaceId == workspace && x.Status == "pending" &&
        (x.Kind == "leave" || x.Kind == "purchase" || x.Kind == "expense"))
        .OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).Take(100).ToListAsync(ct));
});
api.MapGet("/dashboard", async (ClaimsPrincipal user, OpsDbContext db, CancellationToken ct) =>
{
    var records = RecordVisibility.Query(db, user);
    return Results.Ok(new
    {
        employees = await records.CountAsync(x => x.Kind == "employee", ct),
        pendingApprovals = await records.CountAsync(x => x.Status == "pending", ct),
        openTasks = await records.CountAsync(x => x.Kind == "task" && x.Status != "done", ct),
        lowStock = await records.CountAsync(x => x.Kind == "product" && x.Quantity <= (x.ReorderLevel ?? 10), ct)
    });
});
api.MapGet("/audit", async (ClaimsPrincipal user, OpsDbContext db, CancellationToken ct) =>
{
    if (!user.IsInRole("admin")) return Results.Forbid();
    var workspace = Guid.Parse(user.FindFirstValue("workspace")!);
    return Results.Ok(await db.AuditEvents.AsNoTracking().Where(x => x.WorkspaceId == workspace).OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Take(100).ToListAsync(ct));
});
api.MapAiEndpoints();
api.MapDocumentEndpoints();
api.MapWorkflowEndpoints();
api.MapNotificationEndpoints();
api.MapReportEndpoints();
api.MapWorkspaceEndpoints();
api.MapAnalyticsEndpoints();
app.MapHub<NotificationHub>("/hubs/notifications");
app.Run();
public partial class Program;
