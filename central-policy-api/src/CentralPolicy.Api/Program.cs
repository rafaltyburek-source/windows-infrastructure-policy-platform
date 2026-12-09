using System.ComponentModel.DataAnnotations;
using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Negotiate;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.SemanticKernel;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 1_048_576);
var secretsPath = Environment.GetEnvironmentVariable("CENTRAL_POLICY_SECRETS_PATH")
    ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "CentralPolicy",
        "secrets");
builder.Configuration.AddKeyPerFile(secretsPath, optional: true);
var secretConfiguration = new Dictionary<string, string?>();
foreach (var (fileName, configurationKey) in new[]
{
    ("CentralPolicy__AgentToken", "CentralPolicy:AgentToken"),
    ("CentralPolicy__Dashboard__AllowedUsers", "CentralPolicy:Dashboard:AllowedUsers"),
    ("CentralPolicy__Dashboard__AccessMode", "CentralPolicy:Dashboard:AccessMode"),
    ("CentralPolicy__Advisory__Enabled", "CentralPolicy:Advisory:Enabled"),
    ("CentralPolicy__Advisory__Endpoint", "CentralPolicy:Advisory:Endpoint"),
    ("CentralPolicy__Advisory__ModelId", "CentralPolicy:Advisory:ModelId"),
    ("CentralPolicy__Advisory__ApiKey", "CentralPolicy:Advisory:ApiKey"),
    ("CentralPolicy__Advisory__TimeoutSeconds", "CentralPolicy:Advisory:TimeoutSeconds"),
    ("ConnectionStrings__PolicyDatabase", "ConnectionStrings:PolicyDatabase")
})
{
    var secretFile = Path.Combine(secretsPath, fileName);
    if (File.Exists(secretFile))
    {
        secretConfiguration[configurationKey] = File.ReadAllText(secretFile).Trim();
    }
}

builder.Configuration.AddInMemoryCollection(secretConfiguration);

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    options.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
});
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddAuthentication(NegotiateDefaults.AuthenticationScheme).AddNegotiate();
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-Dashboard-CSRF";
    options.Cookie.Name = "__Host-CentralPolicy-Dashboard-CSRF";
    options.Cookie.Path = "/";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Strict;
});
builder.Services.AddHealthChecks().AddCheck<SqlServerHealthCheck>("sql", tags: ["ready"]);
builder.Services.AddDbContext<PolicyDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("PolicyDatabase")));
builder.Services.AddSingleton<IDashboardIdentityResolver, WindowsDashboardIdentityResolver>();
builder.Services.AddScoped<IDashboardAccessStore, SqlDashboardAccessStore>();
builder.Services.AddScoped<DashboardAuthorizer>();
builder.Services.AddSingleton(serviceProvider =>
    GetDashboardAccessOptions(serviceProvider.GetRequiredService<IConfiguration>()));
builder.Services.AddScoped<DashboardService>();
builder.Services.AddScoped<AttributePolicyService>();
builder.Services.AddScoped<FirewallInventoryService>();
builder.Services.AddScoped<FirewallDriftService>();
var allowedWindowsServices = builder.Configuration
    .GetSection("CentralPolicy:Remediation:AllowedServices")
    .GetChildren()
    .Select(item => new AllowedWindowsService(
        item["AttributePrefix"] ?? string.Empty,
        item["ServiceName"] ?? string.Empty))
    .Where(item =>
        !string.IsNullOrWhiteSpace(item.AttributePrefix) &&
        !string.IsNullOrWhiteSpace(item.ServiceName))
    .ToArray();
builder.Services.AddSingleton(new RemediationOptions(allowedWindowsServices));
builder.Services.AddScoped<RemediationService>();
builder.Services.AddHostedService<RemediationReconciliationWorker>();
builder.Services.AddScoped<ReportScheduleService>();
builder.Services.AddHttpClient("AdvisoryReadiness", client =>
{
    client.Timeout = TimeSpan.FromSeconds(5);
});
var advisoryOptions = new AdvisoryOptions(
    builder.Configuration.GetValue<bool>("CentralPolicy:Advisory:Enabled"),
    builder.Configuration["CentralPolicy:Advisory:Endpoint"] ?? string.Empty,
    builder.Configuration["CentralPolicy:Advisory:ModelId"] ?? string.Empty,
    builder.Configuration["CentralPolicy:Advisory:ApiKey"] ?? string.Empty,
    Math.Clamp(
        builder.Configuration.GetValue<int?>("CentralPolicy:Advisory:TimeoutSeconds") ?? 180,
        10,
        600));
builder.Services.AddSingleton(advisoryOptions);
if (advisoryOptions.Enabled)
{
    if (!Uri.TryCreate(advisoryOptions.Endpoint, UriKind.Absolute, out var advisoryEndpoint) ||
        string.IsNullOrWhiteSpace(advisoryOptions.ModelId) ||
        string.IsNullOrWhiteSpace(advisoryOptions.ApiKey) ||
        advisoryOptions.ApiKey.StartsWith('<'))
    {
        throw new InvalidOperationException(
            "Enabled advisory mode requires a valid endpoint, model id, and protected API key.");
    }

    var kernelBuilder = Kernel.CreateBuilder();
    kernelBuilder.AddOpenAIChatCompletion(
        advisoryOptions.ModelId,
        advisoryEndpoint,
        advisoryOptions.ApiKey,
        httpClient: new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(advisoryOptions.TimeoutSeconds)
        });
    builder.Services.AddSingleton(kernelBuilder.Build());
    builder.Services.AddSingleton<IAdvisoryModelClient, SemanticKernelAdvisoryModelClient>();
}
else
{
    builder.Services.AddSingleton<IAdvisoryModelClient, DisabledAdvisoryModelClient>();
}
builder.Services.AddScoped<AdvisoryService>();
builder.Services.AddSingleton(serviceProvider => new BaselinePolicyStore(
    serviceProvider.GetRequiredService<IConfiguration>()["CentralPolicy:BaselineDirectory"]
        ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "CentralPolicy",
            "baselines")));

var app = builder.Build();
var agentToken = app.Configuration["CentralPolicy:AgentToken"];
if (string.IsNullOrWhiteSpace(agentToken) || agentToken.StartsWith('<'))
{
    throw new InvalidOperationException(
        "CentralPolicy:AgentToken must be configured outside source control.");
}
_ = app.Services.GetRequiredService<DashboardAccessOptions>();
app.UseHttpsRedirection();
app.Use(async (context, next) =>
{
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers.XFrameOptions = "DENY";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers["Content-Security-Policy"] =
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; " +
        "img-src 'self' data:; connect-src 'self'; object-src 'none'; " +
        "frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
    await next();
});
app.Use(async (context, next) =>
{
    var dashboardRequest = context.Request.Path.StartsWithSegments("/dashboard") ||
        context.Request.Path.StartsWithSegments("/api/v1/dashboard");
    try
    {
        await next();
    }
    catch (DashboardRequestException exception) when (dashboardRequest && !context.Response.HasStarted)
    {
        context.Response.StatusCode = exception.StatusCode;
        await context.Response.WriteAsJsonAsync(new ProblemDetailsResponse(
            "Dashboard request rejected", exception.Message));
    }
    catch (DashboardDependencyException exception) when (dashboardRequest && !context.Response.HasStarted)
    {
        app.Logger.LogError(exception, "Dashboard identity lookup failed.");
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        await context.Response.WriteAsJsonAsync(new ProblemDetailsResponse(
            "Dashboard dependency unavailable", exception.Message));
    }
    catch (DbUpdateException exception) when (dashboardRequest && !context.Response.HasStarted)
    {
        app.Logger.LogError(exception, "Dashboard database update failed.");
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        await context.Response.WriteAsJsonAsync(new ProblemDetailsResponse(
            "Dashboard database unavailable", "The dashboard request could not be completed."));
    }
    catch (DbException exception) when (dashboardRequest && !context.Response.HasStarted)
    {
        app.Logger.LogError(exception, "Dashboard database request failed.");
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        await context.Response.WriteAsJsonAsync(new ProblemDetailsResponse(
            "Dashboard database unavailable", "The dashboard request could not be completed."));
    }
    catch (TimeoutException exception) when (dashboardRequest && !context.Response.HasStarted)
    {
        app.Logger.LogError(exception, "Dashboard dependency timed out.");
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        await context.Response.WriteAsJsonAsync(new ProblemDetailsResponse(
            "Dashboard dependency unavailable", "The dashboard request timed out."));
    }
});
app.UseAuthentication();
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/health") ||
        context.Request.Path.StartsWithSegments("/swagger") ||
        context.Request.Path == "/")
    {
        await next();
        return;
    }

    var dashboardApi = context.Request.Path.StartsWithSegments("/api/v1/dashboard");
    if (dashboardApi || context.Request.Path.StartsWithSegments("/dashboard"))
    {
        if (context.User.Identity?.IsAuthenticated != true)
        {
            await context.ChallengeAsync();
            return;
        }

        var authorizer = context.RequestServices.GetRequiredService<DashboardAuthorizer>();
        var grant = await authorizer.GetGrantAsync(context.User, context.RequestAborted);
        if (grant is null)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new ProblemDetailsResponse(
                "Forbidden", "The authenticated user is not allowed to access the dashboard."));
            return;
        }

        if (dashboardApi)
        {
            context.Response.Headers.CacheControl = "no-store";
            var accessManagement = context.Request.Path.StartsWithSegments("/api/v1/dashboard/access");
            var mutating = !HttpMethods.IsGet(context.Request.Method) &&
                !HttpMethods.IsHead(context.Request.Method);
            if ((accessManagement || mutating) && grant.Role != DashboardRoles.Admin)
            {
                throw new DashboardRequestException(
                    StatusCodes.Status403Forbidden,
                    "Administrator access is required.");
            }

            if (accessManagement && !grant.CanManageAccess)
            {
                throw new DashboardRequestException(
                    StatusCodes.Status409Conflict,
                    "Dashboard role management is not enabled.");
            }

            if (mutating && grant.RequiresAntiforgery)
            {
                try
                {
                    await context.RequestServices.GetRequiredService<IAntiforgery>()
                        .ValidateRequestAsync(context);
                }
                catch (AntiforgeryValidationException)
                {
                    throw new DashboardRequestException(
                        StatusCodes.Status403Forbidden,
                        "A valid dashboard request verification token is required.");
                }
            }
        }

        context.Items[typeof(DashboardGrant)] = grant;
        await next();
        return;
    }

    if (!TryAuthorize(context.Request, agentToken))
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await context.Response.WriteAsJsonAsync(new ProblemDetailsResponse(
            "Unauthorized", "A valid bearer token is required."));
        return;
    }

    await next();
});
app.UseDefaultFiles();
app.UseStaticFiles();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = _ => false
});
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready")
});
app.MapGet("/", () => Results.Redirect("/dashboard/"));

app.MapGet("/api/v1/dashboard/me", (HttpContext context) =>
    Results.Ok(GetDashboardGrant(context)));

app.MapGet("/api/v1/dashboard/antiforgery", (HttpContext context, IAntiforgery antiforgery) =>
{
    var requestToken = antiforgery.GetAndStoreTokens(context).RequestToken
        ?? throw new InvalidOperationException("The dashboard request token was not created.");
    return Results.Ok(new DashboardAntiforgeryResponse(requestToken));
});

app.MapGet("/api/v1/dashboard/access/users", async (
    IDashboardAccessStore accessStore,
    CancellationToken cancellationToken) =>
    Results.Ok(await accessStore.ListAsync(cancellationToken)));

app.MapPost("/api/v1/dashboard/access/users", async (
    CreateDashboardAssignmentRequest request,
    IDashboardIdentityResolver identities,
    IDashboardAccessStore accessStore,
    HttpContext context,
    CancellationToken cancellationToken) =>
{
    if (!DashboardRoles.IsValid(request.Role))
    {
        throw new DashboardRequestException(
            StatusCodes.Status400BadRequest,
            "Role must be Admin or User.");
    }

    var account = identities.ResolveAccount(request.UserName);
    var assignment = await accessStore.AddAsync(
        account,
        request.Role,
        GetDashboardActor(context),
        cancellationToken);
    return Results.Created($"/api/v1/dashboard/access/users/{assignment.Id}", assignment);
});

app.MapPut("/api/v1/dashboard/access/users/{id:guid}", async (
    Guid id,
    ChangeDashboardRoleRequest request,
    IDashboardAccessStore accessStore,
    HttpContext context,
    CancellationToken cancellationToken) =>
    Results.Ok(await accessStore.ChangeRoleAsync(
        id,
        request.Role,
        GetDashboardActor(context),
        cancellationToken)));

app.MapDelete("/api/v1/dashboard/access/users/{id:guid}", async (
    Guid id,
    IDashboardAccessStore accessStore,
    HttpContext context,
    CancellationToken cancellationToken) =>
{
    await accessStore.RemoveAsync(id, GetDashboardActor(context), cancellationToken);
    return Results.NoContent();
});

app.MapGet("/api/v1/dashboard/overview", async (
    int? staleAfterMinutes,
    DashboardService dashboard,
    HttpContext context,
    CancellationToken cancellationToken) =>
{
    var response = await dashboard.GetOverviewAsync(
        staleAfterMinutes ?? DashboardStatus.DefaultStaleAfterMinutes,
        context.User.Identity?.Name ?? string.Empty,
        cancellationToken);
    return Results.Ok(response);
});

app.MapGet("/api/v1/dashboard/endpoints/{computerName}", async (
    string computerName,
    int? historyLimit,
    DashboardService dashboard,
    CancellationToken cancellationToken) =>
{
    var response = await dashboard.GetEndpointAsync(
        computerName,
        historyLimit ?? 20,
        cancellationToken);
    return response is null ? Results.NotFound() : Results.Ok(response);
});

app.MapGet("/api/v1/dashboard/observations/{id:guid}", async (
    Guid id,
    DashboardService dashboard,
    CancellationToken cancellationToken) =>
{
    var response = await dashboard.GetObservationAsync(id, cancellationToken);
    return response is null ? Results.NotFound() : Results.Ok(response);
});

app.MapGet("/api/v1/dashboard/endpoints/{computerName}/attributes", async (
    string computerName,
    AttributePolicyService policies,
    CancellationToken cancellationToken) =>
{
    var response = await policies.GetEndpointDriftAsync(computerName, cancellationToken);
    return response is null ? Results.NotFound() : Results.Ok(response);
});

app.MapGet("/api/v1/dashboard/endpoints/{computerName}/firewall-inventory", async (
    string computerName,
    FirewallInventoryService firewallInventory,
    CancellationToken cancellationToken) =>
{
    var response = await firewallInventory.GetAsync(computerName, cancellationToken);
    return response is null ? Results.NotFound() : Results.Ok(response);
});

app.MapGet("/api/v1/dashboard/endpoints/{computerName}/firewall-drift", async (
    string computerName,
    FirewallDriftService firewallDrift,
    CancellationToken cancellationToken) =>
{
    var response = await firewallDrift.GetAsync(computerName, cancellationToken);
    return response is null ? Results.NotFound() : Results.Ok(response);
});

app.MapPost("/api/v1/dashboard/endpoints/{computerName}/firewall-baseline", async (
    string computerName,
    FirewallInventoryService firewallInventory,
    CancellationToken cancellationToken) =>
{
    try
    {
        return Results.Ok(await firewallInventory.CaptureAsync(computerName, cancellationToken));
    }
    catch (FirewallInventoryValidationException exception)
    {
        return Results.BadRequest(new ProblemDetailsResponse(
            "Invalid firewall baseline request",
            exception.Message));
    }
});

app.MapPost("/api/v1/dashboard/endpoints/{computerName}/firewall-baseline/{baselineId:guid}/approve", async (
    string computerName,
    Guid baselineId,
    FirewallInventoryService firewallInventory,
    HttpContext context,
    CancellationToken cancellationToken) =>
{
    try
    {
        var response = await firewallInventory.ApproveAsync(
            computerName,
            baselineId,
            context.User.Identity?.Name ?? string.Empty,
            cancellationToken);
        return response is null ? Results.NotFound() : Results.Ok(response);
    }
    catch (FirewallInventoryValidationException exception)
    {
        return Results.BadRequest(new ProblemDetailsResponse(
            "Invalid firewall baseline approval",
            exception.Message));
    }
});

app.MapGet("/api/v1/dashboard/remediation-drifts", async (
    RemediationService remediation,
    CancellationToken cancellationToken) =>
{
    return Results.Ok(await remediation.GetDriftOverviewAsync(cancellationToken));
});

app.MapGet("/api/v1/dashboard/advisory/status", async (
    AdvisoryService advisory,
    CancellationToken cancellationToken) =>
{
    return Results.Ok(await advisory.GetStatusAsync(cancellationToken));
});

app.MapPost("/api/v1/dashboard/endpoints/{computerName}/advisory-analysis", async (
    string computerName,
    AdvisoryAnalysisRequest request,
    AdvisoryService advisory,
    CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(request.AttributeName))
    {
        return (IResult)Results.BadRequest(new ProblemDetailsResponse(
            "Invalid advisory request",
            "AttributeName is required."));
    }

    try
    {
        return Results.Ok(await advisory.AnalyzeAsync(
            computerName,
            request,
            cancellationToken));
    }
    catch (AdvisoryValidationException exception)
    {
        return Results.BadRequest(new ProblemDetailsResponse(
            "Invalid advisory request",
            exception.Message));
    }
    catch (AdvisoryUnavailableException exception)
    {
        return Results.Json(
            new ProblemDetailsResponse(
                "Advisory model unavailable",
                exception.Message),
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }
});

app.MapPost("/api/v1/dashboard/endpoints/{computerName}/remediation-approvals", async (
    string computerName,
    ApproveRemediationRequest request,
    RemediationService remediation,
    HttpContext context,
    CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(request.AttributeName))
    {
        return (IResult)Results.BadRequest(new ProblemDetailsResponse(
            "Invalid remediation approval",
            "AttributeName is required."));
    }

    try
    {
        var response = await remediation.ApproveAsync(
            computerName,
            request,
            context.User.Identity?.Name ?? string.Empty,
            cancellationToken);
        return Results.Accepted(value: response);
    }
    catch (RemediationValidationException exception)
    {
        return Results.BadRequest(new ProblemDetailsResponse(
            "Invalid remediation approval",
            exception.Message));
    }
});

app.MapPost("/api/v1/endpoint-remediation/pull", async (
    RemediationPullRequest request,
    RemediationService remediation,
    CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(request.ComputerName))
    {
        return (IResult)Results.BadRequest(new ProblemDetailsResponse(
            "Invalid remediation pull request",
            "ComputerName is required."));
    }

    return Results.Ok(await remediation.PullAsync(request, cancellationToken));
});

app.MapPost("/api/v1/endpoint-remediation/{commandId:guid}/result", async (
    Guid commandId,
    RemediationResultRequest request,
    RemediationService remediation,
    CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(request.ComputerName) ||
        string.IsNullOrWhiteSpace(request.Message))
    {
        return (IResult)Results.BadRequest(new ProblemDetailsResponse(
            "Invalid remediation result",
            "ComputerName and Message are required."));
    }

    try
    {
        await remediation.CompleteAsync(commandId, request, cancellationToken);
        return Results.Accepted();
    }
    catch (RemediationValidationException exception)
    {
        return Results.BadRequest(new ProblemDetailsResponse(
            "Invalid remediation result",
            exception.Message));
    }
});

app.MapPost("/api/v1/endpoint-schedules", async (
    ReportScheduleRequest request,
    ReportScheduleService schedules,
    CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(request.FullyQualifiedDomainName))
    {
        return (IResult)Results.BadRequest(new ProblemDetailsResponse(
            "Invalid schedule request",
            "FullyQualifiedDomainName is required."));
    }

    try
    {
        return Results.Ok(await schedules.AllocateAsync(
            request.FullyQualifiedDomainName,
            cancellationToken));
    }
    catch (ReportScheduleValidationException exception)
    {
        return Results.BadRequest(new ProblemDetailsResponse(
            "Invalid schedule request",
            exception.Message));
    }
});

app.MapPost("/api/v1/endpoint-observations", async (
    EndpointObservationRequest request,
    PolicyDbContext db,
    CancellationToken cancellationToken) =>
{
    var validation = request.Validate();
    if (validation is not null)
    {
        return (IResult)Results.BadRequest(validation);
    }

    var endpoint = await db.Endpoints
        .SingleOrDefaultAsync(item => item.ComputerName == request.ComputerName, cancellationToken);
    if (endpoint is null)
    {
        endpoint = new Endpoint
        {
            ComputerName = request.ComputerName,
            Id = Guid.NewGuid()
        };
        db.Endpoints.Add(endpoint);
    }

    endpoint.OperatingSystem = request.OperatingSystem;
    endpoint.AgentVersion = request.AgentVersion;
    endpoint.FullyQualifiedDomainName =
        request.FullyQualifiedDomainName?.Trim().TrimEnd('.') ??
        request.ComputerName.Trim().TrimEnd('.');
    endpoint.LastSeenUtc = DateTime.UtcNow;

    var observation = new Observation
    {
        Id = Guid.NewGuid(),
        EndpointId = endpoint.Id,
        SchemaVersion = request.SchemaVersion,
        CollectedAtUtc = request.CollectedAtUtc,
        ReceivedAtUtc = DateTime.UtcNow,
        Payload = JsonSerializer.Serialize(request)
    };
    observation.Results = request.Results.Select(result => new ObservationResult
    {
        Id = Guid.NewGuid(),
        ObservationId = observation.Id,
        CheckName = result.Name,
        Status = result.Status,
        Details = result.Details.GetRawText(),
        CheckedAtUtc = result.CheckedAtUtc
    }).ToList();
    observation.Attributes = EndpointAttributeExtractor.Extract(request)
        .Select(attribute => new ObservationAttribute
        {
            Id = Guid.NewGuid(),
            ObservationId = observation.Id,
            AttributeName = attribute.Name,
            ValueJson = attribute.Value,
            ValueType = attribute.ValueType
        })
        .ToList();
    db.Observations.Add(observation);
    await db.SaveChangesAsync(cancellationToken);

    return (IResult)Results.Accepted(
        $"/api/v1/observations/{observation.Id}",
        new ObservationAcceptedResponse(observation.Id, endpoint.ComputerName, observation.ReceivedAtUtc));
});

app.MapGet("/api/v1/endpoints/{computerName}/latest", async (
    string computerName,
    PolicyDbContext db,
    CancellationToken cancellationToken) =>
{
    var observation = await db.Observations
        .Include(item => item.Results)
        .Join(db.Endpoints, item => item.EndpointId, endpoint => endpoint.Id,
            (item, endpoint) => new { item, endpoint })
        .Where(item => item.endpoint.ComputerName == computerName)
        .OrderByDescending(item => item.item.CollectedAtUtc)
        .Select(item => new ObservationResponse(
            item.item.Id,
            item.endpoint.ComputerName,
            item.item.SchemaVersion,
            item.item.CollectedAtUtc,
            item.item.ReceivedAtUtc,
            item.item.Payload,
            item.item.Results.Select(result => new ResultResponse(
                result.CheckName,
                result.Status,
                result.CheckedAtUtc,
                result.Details)).ToArray()))
        .FirstOrDefaultAsync(cancellationToken);

    return observation is null ? (IResult)Results.NotFound() : Results.Ok(observation);
});

app.MapGet("/api/v1/observations/{id:guid}", async (
    Guid id,
    PolicyDbContext db,
    CancellationToken cancellationToken) =>
{
    var observation = await db.Observations
        .Include(item => item.Endpoint)
        .Include(item => item.Results)
        .Where(item => item.Id == id)
        .Select(item => new ObservationResponse(
            item.Id,
            item.Endpoint.ComputerName,
            item.SchemaVersion,
            item.CollectedAtUtc,
            item.ReceivedAtUtc,
            item.Payload,
            item.Results.Select(result => new ResultResponse(
                result.CheckName,
                result.Status,
                result.CheckedAtUtc,
                result.Details)).ToArray()))
        .SingleOrDefaultAsync(cancellationToken);

    return observation is null ? (IResult)Results.NotFound() : Results.Ok(observation);
});

app.MapGet("/api/v1/endpoints/{computerName}/history", async (
    string computerName,
    int? limit,
    PolicyDbContext db,
    CancellationToken cancellationToken) =>
{
    var take = Math.Clamp(limit ?? 20, 1, 100);
    var observations = await db.Observations
        .Join(db.Endpoints, item => item.EndpointId, endpoint => endpoint.Id,
            (item, endpoint) => new { item, endpoint })
        .Where(item => item.endpoint.ComputerName == computerName)
        .OrderByDescending(item => item.item.CollectedAtUtc)
        .Take(take)
        .Select(item => new
        {
            item.item.Id,
            item.item.SchemaVersion,
            item.item.CollectedAtUtc,
            item.item.ReceivedAtUtc
        })
        .ToArrayAsync(cancellationToken);

    return Results.Ok(observations);
});

app.Run();

static bool TryAuthorize(HttpRequest request, string expectedToken)
{
    if (!request.Headers.TryGetValue("Authorization", out var value) ||
        !value.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
    {
        return false;
    }

    var providedToken = value.ToString()["Bearer ".Length..].Trim();
    return CryptographicOperations.FixedTimeEquals(
        Encoding.UTF8.GetBytes(providedToken),
        Encoding.UTF8.GetBytes(expectedToken));
}

static DashboardAccessOptions GetDashboardAccessOptions(IConfiguration configuration)
{
    var allowedUsers = DashboardAccess.ParseAllowedUsers(
        configuration["CentralPolicy:Dashboard:AllowedUsers"]);
    var mode = configuration["CentralPolicy:Dashboard:AccessMode"]
        ?? DashboardAccessModes.LegacyAllowlist;
    if (mode is not (DashboardAccessModes.LegacyAllowlist or DashboardAccessModes.SqlRoles))
    {
        throw new InvalidOperationException(
            "CentralPolicy:Dashboard:AccessMode must be LegacyAllowlist or SqlRoles.");
    }

    if (mode == DashboardAccessModes.LegacyAllowlist && allowedUsers.Count == 0)
    {
        throw new InvalidOperationException(
            "CentralPolicy:Dashboard:AllowedUsers must contain at least one domain identity.");
    }

    return new DashboardAccessOptions(mode, allowedUsers);
}

static DashboardGrant GetDashboardGrant(HttpContext context) =>
    context.Items[typeof(DashboardGrant)] as DashboardGrant
    ?? throw new InvalidOperationException("Dashboard authorization has not run.");

static DashboardActor GetDashboardActor(HttpContext context)
{
    var grant = GetDashboardGrant(context);
    if (grant.Role != DashboardRoles.Admin || grant.Sid is null)
    {
        throw new DashboardRequestException(
            StatusCodes.Status403Forbidden,
            "Administrator access is required.");
    }

    return new DashboardActor(grant.Sid, grant.UserName);
}

public sealed record EndpointObservationRequest(
    string SchemaVersion,
    string AgentVersion,
    DateTime CollectedAtUtc,
    string ComputerName,
    string OperatingSystem,
    IReadOnlyList<CheckResultRequest> Results,
    string? FullyQualifiedDomainName = null)
{
    public ProblemDetailsResponse? Validate()
    {
        if (string.IsNullOrWhiteSpace(SchemaVersion) ||
            string.IsNullOrWhiteSpace(AgentVersion) ||
            string.IsNullOrWhiteSpace(ComputerName) ||
            string.IsNullOrWhiteSpace(OperatingSystem))
        {
            return new ProblemDetailsResponse("Invalid observation", "Required fields are missing.");
        }

        if (ComputerName.Length > 255 || SchemaVersion.Length > 20 ||
            AgentVersion.Length > 50 || OperatingSystem.Length > 255 ||
            (FullyQualifiedDomainName is not null &&
                BaselinePolicyStore.NormalizeFqdn(FullyQualifiedDomainName) is null))
        {
            return new ProblemDetailsResponse(
                "Invalid observation",
                "A field exceeds its maximum length or the FQDN is invalid.");
        }

        if (Results is null || Results.Count is < 1 or > 100)
        {
            return new ProblemDetailsResponse("Invalid observation", "Results must contain 1 to 100 checks.");
        }

        if (Results.Any(result =>
                string.IsNullOrWhiteSpace(result.Name) ||
                result.Name.Length > 100 ||
                result.Status is not ("Pass" or "Fail" or "Error")))
        {
            return new ProblemDetailsResponse("Invalid observation", "A result has an invalid name or status.");
        }

        return null;
    }
}

public sealed record CheckResultRequest(
    string Name,
    string Status,
    DateTime CheckedAtUtc,
    JsonElement Details);

public sealed record ObservationAcceptedResponse(Guid ObservationId, string ComputerName, DateTime ReceivedAtUtc);
public sealed record ProblemDetailsResponse(string Title, string Detail);
public sealed record ObservationResponse(
    Guid Id,
    string ComputerName,
    string SchemaVersion,
    DateTime CollectedAtUtc,
    DateTime ReceivedAtUtc,
    string Payload,
    IReadOnlyList<ResultResponse> Results);
public sealed record ResultResponse(string Name, string Status, DateTime CheckedAtUtc, string Details);

public sealed class Endpoint
{
    public Guid Id { get; set; }
    [MaxLength(255)] public required string ComputerName { get; set; }
    [MaxLength(255)] public string? FullyQualifiedDomainName { get; set; }
    [MaxLength(255)] public string? OperatingSystem { get; set; }
    [MaxLength(50)] public string? AgentVersion { get; set; }
    public DateTime LastSeenUtc { get; set; }
    public ICollection<Observation> Observations { get; set; } = [];
}

public sealed class Observation
{
    public Guid Id { get; set; }
    public Guid EndpointId { get; set; }
    [MaxLength(20)] public required string SchemaVersion { get; set; }
    public DateTime CollectedAtUtc { get; set; }
    public DateTime ReceivedAtUtc { get; set; }
    public required string Payload { get; set; }
    public Endpoint Endpoint { get; set; } = null!;
    public ICollection<ObservationResult> Results { get; set; } = [];
    public ICollection<ObservationAttribute> Attributes { get; set; } = [];
}

public sealed class ObservationResult
{
    public Guid Id { get; set; }
    public Guid ObservationId { get; set; }
    [MaxLength(100)] public required string CheckName { get; set; }
    [MaxLength(20)] public required string Status { get; set; }
    public required string Details { get; set; }
    public DateTime CheckedAtUtc { get; set; }
    public Observation Observation { get; set; } = null!;
}

public sealed class ObservationAttribute
{
    public Guid Id { get; set; }
    public Guid ObservationId { get; set; }
    [MaxLength(200)] public required string AttributeName { get; set; }
    public required string ValueJson { get; set; }
    [MaxLength(20)] public required string ValueType { get; set; }
    public Observation Observation { get; set; } = null!;
}

public sealed class AttributePolicy
{
    public Guid Id { get; set; }
    [MaxLength(100)] public required string Name { get; set; }
    [MaxLength(500)] public string? Description { get; set; }
    [MaxLength(30)] public required string EnforcementMode { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public ICollection<PolicyAttribute> Attributes { get; set; } = [];
    public ICollection<EndpointPolicyAssignment> Assignments { get; set; } = [];
}

public sealed class PolicyAttribute
{
    public Guid Id { get; set; }
    public Guid PolicyId { get; set; }
    [MaxLength(200)] public required string AttributeName { get; set; }
    public required string ExpectedValueJson { get; set; }
    [MaxLength(20)] public required string ValueType { get; set; }
    public bool IsActive { get; set; }
    public AttributePolicy Policy { get; set; } = null!;
}

public sealed class EndpointPolicyAssignment
{
    public Guid EndpointId { get; set; }
    public Guid PolicyId { get; set; }
    public bool IsActive { get; set; }
    public DateTime AssignedAtUtc { get; set; }
    public Endpoint Endpoint { get; set; } = null!;
    public AttributePolicy Policy { get; set; } = null!;
}

public sealed class PolicyDbContext(DbContextOptions<PolicyDbContext> options) : DbContext(options)
{
    public DbSet<Endpoint> Endpoints => Set<Endpoint>();
    public DbSet<Observation> Observations => Set<Observation>();
    public DbSet<ObservationResult> ObservationResults => Set<ObservationResult>();
    public DbSet<ObservationAttribute> ObservationAttributes => Set<ObservationAttribute>();
    public DbSet<AttributePolicy> AttributePolicies => Set<AttributePolicy>();
    public DbSet<PolicyAttribute> PolicyAttributes => Set<PolicyAttribute>();
    public DbSet<EndpointPolicyAssignment> EndpointPolicyAssignments => Set<EndpointPolicyAssignment>();
    public DbSet<ReportScheduleSlot> ReportScheduleSlots => Set<ReportScheduleSlot>();
    public DbSet<RemediationCommand> RemediationCommands => Set<RemediationCommand>();
    public DbSet<FirewallBaseline> FirewallBaselines => Set<FirewallBaseline>();
    public DbSet<RemediationCommandAuditEvent> RemediationCommandAuditEvents =>
        Set<RemediationCommandAuditEvent>();
    public DbSet<DashboardAccessAssignment> DashboardAccessAssignments =>
        Set<DashboardAccessAssignment>();
    public DbSet<DashboardAccessAuditEvent> DashboardAccessAuditEvents =>
        Set<DashboardAccessAuditEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("central_policy");
        modelBuilder.Entity<Endpoint>().HasIndex(item => item.ComputerName).IsUnique();
        modelBuilder.Entity<Endpoint>()
            .HasIndex(item => item.FullyQualifiedDomainName)
            .IsUnique()
            .HasFilter("[FullyQualifiedDomainName] IS NOT NULL");
        modelBuilder.Entity<Observation>()
            .HasIndex(item => new { item.EndpointId, item.CollectedAtUtc });
        modelBuilder.Entity<Observation>()
            .HasOne(item => item.Endpoint)
            .WithMany(item => item.Observations)
            .HasForeignKey(item => item.EndpointId);
        modelBuilder.Entity<ObservationResult>()
            .HasOne(item => item.Observation)
            .WithMany(item => item.Results)
            .HasForeignKey(item => item.ObservationId);
        modelBuilder.Entity<ObservationAttribute>()
            .HasIndex(item => new { item.ObservationId, item.AttributeName })
            .IsUnique();
        modelBuilder.Entity<ObservationAttribute>()
            .HasOne(item => item.Observation)
            .WithMany(item => item.Attributes)
            .HasForeignKey(item => item.ObservationId);
        modelBuilder.Entity<AttributePolicy>()
            .HasIndex(item => item.Name)
            .IsUnique();
        modelBuilder.Entity<PolicyAttribute>()
            .HasIndex(item => new { item.PolicyId, item.AttributeName })
            .IsUnique();
        modelBuilder.Entity<PolicyAttribute>()
            .HasOne(item => item.Policy)
            .WithMany(item => item.Attributes)
            .HasForeignKey(item => item.PolicyId);
        modelBuilder.Entity<EndpointPolicyAssignment>()
            .HasKey(item => new { item.EndpointId, item.PolicyId });
        modelBuilder.Entity<EndpointPolicyAssignment>()
            .HasOne(item => item.Endpoint)
            .WithMany()
            .HasForeignKey(item => item.EndpointId);
        modelBuilder.Entity<EndpointPolicyAssignment>()
            .HasOne(item => item.Policy)
            .WithMany(item => item.Assignments)
            .HasForeignKey(item => item.PolicyId);
        modelBuilder.Entity<FirewallBaseline>()
            .HasIndex(item => new { item.EndpointId, item.Revision })
            .IsUnique();
        modelBuilder.Entity<FirewallBaseline>()
            .HasOne(item => item.Endpoint)
            .WithMany()
            .HasForeignKey(item => item.EndpointId);
        modelBuilder.Entity<ReportScheduleSlot>()
            .HasKey(item => item.FullyQualifiedDomainName);
        modelBuilder.Entity<ReportScheduleSlot>()
            .HasIndex(item => item.SlotMilliseconds)
            .IsUnique();
        modelBuilder.Entity<RemediationCommand>()
            .HasIndex(item => new { item.EndpointId, item.Status, item.CreatedAtUtc });
        modelBuilder.Entity<RemediationCommand>()
            .Property(item => item.Status)
            .IsConcurrencyToken();
        modelBuilder.Entity<RemediationCommand>()
            .HasOne(item => item.Endpoint)
            .WithMany()
            .HasForeignKey(item => item.EndpointId);
        modelBuilder.Entity<RemediationCommandAuditEvent>()
            .HasIndex(item => new { item.CommandId, item.OccurredAtUtc });
        modelBuilder.Entity<RemediationCommandAuditEvent>()
            .HasOne(item => item.Command)
            .WithMany(item => item.AuditEvents)
            .HasForeignKey(item => item.CommandId);
        modelBuilder.Entity<DashboardAccessAssignment>()
            .HasIndex(item => item.Sid)
            .IsUnique();
        modelBuilder.Entity<DashboardAccessAssignment>()
            .HasIndex(item => item.Role);
        modelBuilder.Entity<DashboardAccessAuditEvent>()
            .HasIndex(item => item.OccurredAtUtc)
            .IsDescending();
    }
}

public sealed class ReportScheduleSlot
{
    [MaxLength(255)] public required string FullyQualifiedDomainName { get; set; }
    public int SlotMilliseconds { get; set; }
    public DateTime AssignedAtUtc { get; set; }
}

public sealed class SqlServerHealthCheck(
    PolicyDbContext db,
    ILogger<SqlServerHealthCheck> logger) : Microsoft.Extensions.Diagnostics.HealthChecks.IHealthCheck
{
    public async Task<Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult> CheckHealthAsync(
        Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await db.Database.CanConnectAsync(cancellationToken)
                ? Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Healthy()
                : Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Unhealthy();
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "SQL Server readiness check failed.");
            return Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Unhealthy(
                "SQL Server is unavailable.", exception);
        }
    }

}

public partial class Program { }
