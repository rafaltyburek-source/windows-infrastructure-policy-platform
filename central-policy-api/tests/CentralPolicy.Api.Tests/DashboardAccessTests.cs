using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Principal;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Encodings.Web;
using System.Xml.Linq;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Negotiate;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

public sealed class DashboardAccessTests
{
    [WindowsFact]
    [SupportedOSPlatform("windows")]
    public void WindowsResolverUsesTheAuthenticatedSidAndRejectsGroups()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var resolver = new WindowsDashboardIdentityResolver();
        var actor = resolver.GetCurrent(new ClaimsPrincipal(identity));
        Assert.Equal(identity.User?.Value, actor?.Sid);

        var groupSid = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var groupName = groupSid.Translate(typeof(NTAccount)).Value;
        var exception = Assert.Throws<DashboardRequestException>(() => resolver.ResolveAccount(groupName));
        Assert.Equal(StatusCodes.Status400BadRequest, exception.StatusCode);
    }

    [Fact]
    public async Task DashboardRequiresAnAuthenticatedAssignedIdentity()
    {
        await using var environment = new DashboardTestEnvironment();
        using var anonymous = environment.CreateClient();
        using var viewer = environment.CreateClient(DashboardTestEnvironment.ViewerSid, "DOMAIN\\viewer");
        using var unknown = environment.CreateClient("S-1-5-21-100-200-300-9999", "DOMAIN\\unknown");

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/dashboard/")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/v1/dashboard/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await unknown.GetAsync("/api/v1/dashboard/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync("/dashboard/")).StatusCode);

        var grant = await viewer.GetFromJsonAsync<DashboardGrant>("/api/v1/dashboard/me");
        Assert.NotNull(grant);
        Assert.Equal(DashboardRoles.User, grant.Role);
        Assert.False(grant.CanManageAccess);
    }

    [Fact]
    public async Task RolesFollowTheAuthenticatedSidNotTheDisplayedUserName()
    {
        await using var environment = new DashboardTestEnvironment();
        using var renamed = environment.CreateClient(
            DashboardTestEnvironment.AdminSid, "DOMAIN\\renamed-admin");
        using var reusedName = environment.CreateClient(
            "S-1-5-21-100-200-300-9999", "DOMAIN\\admin");

        var grant = await renamed.GetFromJsonAsync<DashboardGrant>("/api/v1/dashboard/me");
        Assert.Equal(DashboardRoles.Admin, grant?.Role);
        Assert.Equal(HttpStatusCode.Forbidden, (await reusedName.GetAsync("/api/v1/dashboard/me")).StatusCode);
    }

    [Theory]
    [InlineData("GET", "/api/v1/dashboard/access/users")]
    [InlineData("POST", "/api/v1/dashboard/access/users")]
    [InlineData("PUT", "/api/v1/dashboard/access/users/00000000-0000-0000-0000-000000000001")]
    [InlineData("DELETE", "/api/v1/dashboard/access/users/00000000-0000-0000-0000-000000000001")]
    [InlineData("POST", "/api/v1/dashboard/endpoints/HOST/firewall-baseline")]
    [InlineData("POST", "/api/v1/dashboard/endpoints/HOST/firewall-baseline/00000000-0000-0000-0000-000000000001/approve")]
    [InlineData("POST", "/api/v1/dashboard/endpoints/HOST/remediation-approvals")]
    [InlineData("POST", "/api/v1/dashboard/endpoints/HOST/advisory-analysis")]
    public async Task ViewerCannotInvokeAdministrativeOperationsDirectly(string method, string path)
    {
        await using var environment = new DashboardTestEnvironment();
        using var viewer = environment.CreateClient(DashboardTestEnvironment.ViewerSid, "DOMAIN\\viewer");
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method is "POST" or "PUT")
        {
            request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
        }

        using var response = await viewer.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetailsResponse>();
        Assert.Equal("Administrator access is required.", problem?.Detail);

        using var db = environment.CreateContext();
        Assert.Empty(await db.DashboardAccessAuditEvents.ToArrayAsync());
    }

    [Fact]
    public async Task AdministratorChangesAreCsrfProtectedAndAuditedAtomically()
    {
        await using var environment = new DashboardTestEnvironment();
        using var admin = environment.CreateClient(DashboardTestEnvironment.AdminSid, "DOMAIN\\admin");

        using var withoutToken = await admin.PostAsJsonAsync(
            "/api/v1/dashboard/access/users",
            new CreateDashboardAssignmentRequest("DOMAIN\\newuser", DashboardRoles.User));
        Assert.Equal(HttpStatusCode.Forbidden, withoutToken.StatusCode);

        await AddRequestTokenAsync(admin);
        using var addedResponse = await admin.PostAsJsonAsync(
            "/api/v1/dashboard/access/users",
            new CreateDashboardAssignmentRequest("DOMAIN\\newuser", DashboardRoles.User));
        Assert.Equal(HttpStatusCode.Created, addedResponse.StatusCode);
        var added = await addedResponse.Content.ReadFromJsonAsync<DashboardAssignmentResponse>();
        Assert.NotNull(added);
        Assert.Equal(DashboardTestEnvironment.NewUserSid, added.Sid);

        using var changed = await admin.PutAsJsonAsync(
            $"/api/v1/dashboard/access/users/{added.Id}",
            new ChangeDashboardRoleRequest(DashboardRoles.Admin));
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        using var removed = await admin.DeleteAsync($"/api/v1/dashboard/access/users/{added.Id}");
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);

        using var db = environment.CreateContext();
        Assert.False(await db.DashboardAccessAssignments.AnyAsync(item => item.Id == added.Id));
        var events = await db.DashboardAccessAuditEvents
            .Where(item => item.AssignmentId == added.Id)
            .OrderBy(item => item.OccurredAtUtc)
            .ToArrayAsync();
        Assert.Equal(["Added", "RoleChanged", "Removed"], events.Select(item => item.EventType));
        Assert.Equal([null, "User", "Admin"], events.Select(item => item.PreviousRole));
        Assert.Equal(["User", "Admin", null], events.Select(item => item.NewRole));
        Assert.All(events, item => Assert.Equal(DashboardTestEnvironment.AdminSid, item.ActorSid));
    }

    [Fact]
    public async Task AnotherUsersAntiforgeryTokenCannotAuthorizeAnAdministratorRequest()
    {
        await using var environment = new DashboardTestEnvironment();
        using var admin = environment.CreateClient(DashboardTestEnvironment.AdminSid, "DOMAIN\\admin");
        using var viewer = environment.CreateClient(DashboardTestEnvironment.ViewerSid, "DOMAIN\\viewer");
        var viewerToken = await viewer.GetFromJsonAsync<DashboardAntiforgeryResponse>(
            "/api/v1/dashboard/antiforgery");
        Assert.NotNull(viewerToken);
        await admin.GetAsync("/api/v1/dashboard/antiforgery");
        admin.DefaultRequestHeaders.Add("X-Dashboard-CSRF", viewerToken.RequestToken);

        using var response = await admin.PostAsJsonAsync(
            "/api/v1/dashboard/access/users",
            new CreateDashboardAssignmentRequest("DOMAIN\\newuser", DashboardRoles.User));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        using var db = environment.CreateContext();
        Assert.False(await db.DashboardAccessAssignments.AnyAsync(
            item => item.Sid == DashboardTestEnvironment.NewUserSid));
    }

    [Fact]
    public async Task LastAdministratorCannotBeDemotedOrRemoved()
    {
        await using var environment = new DashboardTestEnvironment();
        using var admin = environment.CreateClient(DashboardTestEnvironment.AdminSid, "DOMAIN\\admin");
        await AddRequestTokenAsync(admin);

        using var demotion = await admin.PutAsJsonAsync(
            $"/api/v1/dashboard/access/users/{environment.AdminId}",
            new ChangeDashboardRoleRequest(DashboardRoles.User));
        using var removal = await admin.DeleteAsync(
            $"/api/v1/dashboard/access/users/{environment.AdminId}");
        Assert.Equal(HttpStatusCode.Conflict, demotion.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, removal.StatusCode);

        using var db = environment.CreateContext();
        Assert.Equal(
            DashboardRoles.Admin,
            (await db.DashboardAccessAssignments.SingleAsync(item => item.Id == environment.AdminId)).Role);
        Assert.Empty(await db.DashboardAccessAuditEvents.ToArrayAsync());
    }

    [Fact]
    public async Task ConcurrentDemotionsCannotRemoveAllAdministrators()
    {
        var databaseName = $"dashboard-access-{Guid.NewGuid():N}";
        var connectionString = $"Data Source={databaseName};Mode=Memory;Cache=Shared;Default Timeout=1";
        await using var root = new SqliteConnection(connectionString);
        await root.OpenAsync();
        var options = new DbContextOptionsBuilder<PolicyDbContext>()
            .UseSqlite(connectionString)
            .Options;
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var secondSid = "S-1-5-21-100-200-300-1004";
        var now = DateTime.UtcNow;
        await using (var setup = new PolicyDbContext(options))
        {
            await setup.Database.EnsureCreatedAsync();
            setup.DashboardAccessAssignments.AddRange(
                new DashboardAccessAssignment
                {
                    Id = firstId,
                    Sid = DashboardTestEnvironment.AdminSid,
                    UserName = "DOMAIN\\admin",
                    Role = DashboardRoles.Admin,
                    CreatedAtUtc = now,
                    CreatedBy = "test",
                    UpdatedAtUtc = now,
                    UpdatedBy = "test"
                },
                new DashboardAccessAssignment
                {
                    Id = secondId,
                    Sid = secondSid,
                    UserName = "DOMAIN\\second",
                    Role = DashboardRoles.Admin,
                    CreatedAtUtc = now,
                    CreatedBy = "test",
                    UpdatedAtUtc = now,
                    UpdatedBy = "test"
                });
            await setup.SaveChangesAsync();
        }

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<Exception?> DemoteAsync(Guid id, DashboardActor actor)
        {
            await gate.Task;
            await using var db = new PolicyDbContext(options);
            try
            {
                await new SqlDashboardAccessStore(db).ChangeRoleAsync(
                    id, DashboardRoles.User, actor, CancellationToken.None);
                return null;
            }
            catch (Exception exception) when (exception is DashboardRequestException or SqliteException or DbUpdateException)
            {
                return exception;
            }
        }

        var first = Task.Run(() => DemoteAsync(
            firstId, new DashboardActor(DashboardTestEnvironment.AdminSid, "DOMAIN\\admin")));
        var second = Task.Run(() => DemoteAsync(
            secondId, new DashboardActor(secondSid, "DOMAIN\\second")));
        gate.SetResult();
        var results = await Task.WhenAll(first, second);

        await using var verify = new PolicyDbContext(options);
        var remaining = await verify.DashboardAccessAssignments.CountAsync(item => item.Role == DashboardRoles.Admin);
        Assert.True(remaining >= 1);
        Assert.Contains(results, result => result is not null);
        Assert.Equal(results.Count(result => result is null), await verify.DashboardAccessAuditEvents.CountAsync());
    }

    [Fact]
    public async Task RevocationTakesEffectOnNextRequestWithoutBreakingAgentIngestion()
    {
        await using var environment = new DashboardTestEnvironment();
        using var admin = environment.CreateClient(DashboardTestEnvironment.AdminSid, "DOMAIN\\admin");
        using var viewer = environment.CreateClient(DashboardTestEnvironment.ViewerSid, "DOMAIN\\viewer");
        using var agent = environment.CreateClient();
        agent.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            DashboardTestEnvironment.AgentToken);

        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync("/api/v1/dashboard/me")).StatusCode);
        await AddRequestTokenAsync(admin);
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await admin.DeleteAsync($"/api/v1/dashboard/access/users/{environment.ViewerId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync("/api/v1/dashboard/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync("/dashboard/")).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await viewer.GetAsync("/api/v1/endpoints/HOST/latest")).StatusCode);

        var observation = new EndpointObservationRequest(
            "1.0",
            "1.0",
            DateTime.UtcNow,
            "HOST",
            "Windows Server",
            [new CheckResultRequest("QualysVersion", "Pass", DateTime.UtcNow, Json("{}"))],
            "host.example.test");
        using var accepted = await agent.PostAsJsonAsync("/api/v1/endpoint-observations", observation);
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        using var db = environment.CreateContext();
        Assert.Single(await db.Observations.ToArrayAsync());
    }

    [Fact]
    public async Task InstalledApplicationsAreVisibleWithoutABaselineAndDisappearAfterUninstall()
    {
        await using var environment = new DashboardTestEnvironment();
        using var agent = environment.CreateClient();
        agent.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", DashboardTestEnvironment.AgentToken);
        using var viewer = environment.CreateClient(DashboardTestEnvironment.ViewerSid, "DOMAIN\\viewer");
        var collectedAt = DateTime.UtcNow;
        var observation = new EndpointObservationRequest(
            "1.0", "0.1.20", collectedAt, "APPLICATIONS", "Windows Server",
            [
                new CheckResultRequest("ChromeVersion", "Pass", collectedAt,
                    Json("""{"Installed":true,"Version":"131.0.1.2"}""")),
                new CheckResultRequest("NotepadPlusPlusVersion", "Pass", collectedAt,
                    Json("""{"Installed":true,"Version":"8.8.8"}""")),
                new CheckResultRequest("PendingReboot", "Pass", collectedAt,
                    Json("""{"PendingReboot":false}"""))
            ], "applications.example.test");
        using var accepted = await agent.PostAsJsonAsync("/api/v1/endpoint-observations", observation);
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);

        var detail = await viewer.GetFromJsonAsync<DashboardEndpointResponse>(
            "/api/v1/dashboard/endpoints/APPLICATIONS");
        Assert.NotNull(detail);
        Assert.Null(detail.AttributeDrift?.PolicyName);
        Assert.Contains(detail.OperationalFacts, fact =>
            fact.AttributeName == "software.google.chrome.version" && fact.Value == "\"131.0.1.2\"");
        Assert.Contains(detail.OperationalFacts, fact =>
            fact.AttributeName == "software.notepadplusplus.version" && fact.Value == "\"8.8.8\"");
        Assert.Contains(detail.OperationalFacts, fact => fact.AttributeName == "PendingReboot");

        var withoutApplications = observation with
        {
            CollectedAtUtc = collectedAt.AddMinutes(1),
            Results = [observation.Results[2]]
        };
        using var uninstalled = await agent.PostAsJsonAsync("/api/v1/endpoint-observations", withoutApplications);
        Assert.Equal(HttpStatusCode.Accepted, uninstalled.StatusCode);
        detail = await viewer.GetFromJsonAsync<DashboardEndpointResponse>(
            "/api/v1/dashboard/endpoints/APPLICATIONS");
        Assert.NotNull(detail);
        Assert.Equal("PendingReboot", Assert.Single(detail.OperationalFacts).AttributeName);
        using var db = environment.CreateContext();
        Assert.Empty(await db.AttributePolicies.ToArrayAsync());
        Assert.Empty(await db.DashboardAccessAuditEvents.ToArrayAsync());
    }

    [Fact]
    public async Task SqlRoleStoreFailureDoesNotFallBackToLegacyAllowlist()
    {
        await using var environment = new DashboardTestEnvironment();
        using var failedFactory = environment.Factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IDashboardAccessStore>();
                services.AddScoped<IDashboardAccessStore, UnavailableDashboardAccessStore>();
            }));
        using var viewer = environment.CreateClient(
            DashboardTestEnvironment.ViewerSid,
            "DOMAIN\\viewer",
            failedFactory);

        Assert.Equal(
            HttpStatusCode.ServiceUnavailable,
            (await viewer.GetAsync("/api/v1/dashboard/me")).StatusCode);
        Assert.Equal(
            HttpStatusCode.ServiceUnavailable,
            (await viewer.GetAsync("/dashboard/")).StatusCode);
    }

    [Fact]
    public async Task ViewerReadsDoNotReconcileStaleClaimsButTheWorkerDoes()
    {
        await using var environment = new DashboardTestEnvironment();
        var commandId = await environment.AddStaleClaimAsync();
        using var viewer = environment.CreateClient(DashboardTestEnvironment.ViewerSid, "DOMAIN\\viewer");

        Assert.Equal(
            HttpStatusCode.OK,
            (await viewer.GetAsync("/api/v1/dashboard/endpoints/HOST/attributes")).StatusCode);
        Assert.Equal(
            HttpStatusCode.OK,
            (await viewer.GetAsync("/api/v1/dashboard/remediation-drifts")).StatusCode);
        using (var before = environment.CreateContext())
        {
            Assert.Equal(
                RemediationCommandStatus.Claimed,
                (await before.RemediationCommands.AsNoTracking().SingleAsync(item => item.Id == commandId)).Status);
            Assert.Empty(await before.RemediationCommandAuditEvents.ToArrayAsync());
        }

        using var db = environment.CreateContext();
        var remediation = environment.CreateRemediation(db);
        await remediation.ReconcileStaleClaimsAsync(CancellationToken.None);
        await remediation.ReconcileStaleClaimsAsync(CancellationToken.None);
        Assert.Equal(
            RemediationCommandStatus.Failed,
            (await db.RemediationCommands.AsNoTracking().SingleAsync(item => item.Id == commandId)).Status);
        var audit = await db.RemediationCommandAuditEvents.ToArrayAsync();
        Assert.Single(audit);
        Assert.Equal("Failed", audit[0].EventType);
    }

    [Fact]
    public async Task AResultCannotOverwriteAConcurrentStaleClaimReconciliation()
    {
        await using var environment = new DashboardTestEnvironment();
        var commandId = await environment.AddStaleClaimAsync();
        using var resultDb = environment.CreateContext();
        using var workerDb = environment.CreateContext();
        await resultDb.RemediationCommands.SingleAsync(item => item.Id == commandId);
        await environment.CreateRemediation(workerDb).ReconcileStaleClaimsAsync(CancellationToken.None);

        var exception = await Assert.ThrowsAsync<RemediationValidationException>(() =>
            environment.CreateRemediation(resultDb).CompleteAsync(
                commandId,
                new RemediationResultRequest("HOST", null, true, "Succeeded", "Running", null),
                CancellationToken.None));
        Assert.Contains("status changed", exception.Message);
        using var verify = environment.CreateContext();
        Assert.Equal(
            RemediationCommandStatus.Failed,
            (await verify.RemediationCommands.AsNoTracking().SingleAsync(item => item.Id == commandId)).Status);
        Assert.Single(await verify.RemediationCommandAuditEvents.ToArrayAsync());
    }

    [Fact]
    public async Task FailedAuditInsertRollsBackTheAssignment()
    {
        await using var environment = new DashboardTestEnvironment();
        using var db = environment.CreateContext();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER RejectDashboardAudit BEFORE INSERT ON DashboardAccessAuditEvents
            BEGIN SELECT RAISE(FAIL, 'Audit unavailable'); END;
            """);
        var store = new SqlDashboardAccessStore(db);

        await Assert.ThrowsAsync<DbUpdateException>(() => store.AddAsync(
            new DashboardAccount(DashboardTestEnvironment.NewUserSid, "DOMAIN\\newuser"),
            DashboardRoles.User,
            new DashboardActor(DashboardTestEnvironment.AdminSid, "DOMAIN\\admin"),
            CancellationToken.None));

        using var verify = environment.CreateContext();
        Assert.False(await verify.DashboardAccessAssignments.AnyAsync(
            item => item.Sid == DashboardTestEnvironment.NewUserSid));
        Assert.Empty(await verify.DashboardAccessAuditEvents.ToArrayAsync());
    }

    [Fact]
    public async Task ARevokedAdministratorCannotUseAnInFlightManagementRequest()
    {
        await using var environment = new DashboardTestEnvironment();
        using var db = environment.CreateContext();
        var store = new SqlDashboardAccessStore(db);

        var exception = await Assert.ThrowsAsync<DashboardRequestException>(() => store.AddAsync(
            new DashboardAccount(DashboardTestEnvironment.NewUserSid, "DOMAIN\\newuser"),
            DashboardRoles.User,
            new DashboardActor(DashboardTestEnvironment.ViewerSid, "DOMAIN\\viewer"),
            CancellationToken.None));
        Assert.Equal(StatusCodes.Status403Forbidden, exception.StatusCode);
        Assert.False(await db.DashboardAccessAssignments.AnyAsync(
            item => item.Sid == DashboardTestEnvironment.NewUserSid));
    }

    [Fact]
    public async Task LegacyModePreservesExistingOperationsWithoutEnablingRoleManagement()
    {
        await using var environment = new DashboardTestEnvironment(DashboardAccessModes.LegacyAllowlist);
        using var viewer = environment.CreateClient(DashboardTestEnvironment.ViewerSid, "DOMAIN\\viewer");

        var grant = await viewer.GetFromJsonAsync<DashboardGrant>("/api/v1/dashboard/me");
        Assert.NotNull(grant);
        Assert.Equal(DashboardRoles.Admin, grant.Role);
        Assert.False(grant.CanManageAccess);
        Assert.False(grant.RequiresAntiforgery);
        Assert.Equal(
            HttpStatusCode.Conflict,
            (await viewer.GetAsync("/api/v1/dashboard/access/users")).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await viewer.PostAsJsonAsync(
                "/api/v1/dashboard/endpoints/HOST/advisory-analysis",
                new AdvisoryAnalysisRequest(""))).StatusCode);
    }

    private static System.Text.Json.JsonElement Json(string value) =>
        System.Text.Json.JsonDocument.Parse(value).RootElement.Clone();

    private static async Task AddRequestTokenAsync(HttpClient client)
    {
        var token = await client.GetFromJsonAsync<DashboardAntiforgeryResponse>(
            "/api/v1/dashboard/antiforgery");
        Assert.NotNull(token);
        client.DefaultRequestHeaders.Add("X-Dashboard-CSRF", token.RequestToken);
    }
}

public sealed class DashboardTestEnvironment : IAsyncDisposable
{
    public const string AdminSid = "S-1-5-21-100-200-300-1001";
    public const string ViewerSid = "S-1-5-21-100-200-300-1002";
    public const string NewUserSid = "S-1-5-21-100-200-300-1003";
    public const string AgentToken = "test-agent-token";

    private readonly SqliteConnection connection;
    private readonly DbContextOptions<PolicyDbContext> options;
    private readonly string baselineDirectory = Path.Combine(
        Path.GetTempPath(), $"central-policy-missing-baseline-{Guid.NewGuid():N}");

    public Guid AdminId { get; } = Guid.NewGuid();
    public Guid ViewerId { get; } = Guid.NewGuid();
    public WebApplicationFactory<Program> Factory { get; }

    public DashboardTestEnvironment(string mode = DashboardAccessModes.SqlRoles)
    {
        connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        options = new DbContextOptionsBuilder<PolicyDbContext>()
            .UseSqlite(connection)
            .Options;
        using (var db = CreateContext())
        {
            db.Database.EnsureCreated();
            var now = DateTime.UtcNow;
            db.DashboardAccessAssignments.AddRange(
                Assignment(AdminId, AdminSid, "DOMAIN\\admin", DashboardRoles.Admin, now),
                Assignment(ViewerId, ViewerSid, "DOMAIN\\viewer", DashboardRoles.User, now));
            db.SaveChanges();
        }

        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["CentralPolicy:AgentToken"] = AgentToken,
                    ["CentralPolicy:Dashboard:AccessMode"] = mode,
                    ["CentralPolicy:Dashboard:AllowedUsers"] = "DOMAIN\\admin;DOMAIN\\viewer",
                    ["CentralPolicy:BaselineDirectory"] = baselineDirectory
                }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<PolicyDbContext>();
                services.RemoveAll<DbContextOptions<PolicyDbContext>>();
                services.AddDbContext<PolicyDbContext>(builder => builder.UseSqlite(connection));
                services.RemoveAll<IDashboardIdentityResolver>();
                services.AddSingleton<IDashboardIdentityResolver, TestDashboardIdentityResolver>();
                services.RemoveAll<IDataProtectionProvider>();
                services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
                services.PostConfigure<KeyManagementOptions>(options =>
                    options.XmlRepository = new TestXmlRepository());
                services.AddAuthentication(options =>
                {
                    options.DefaultAuthenticateScheme = TestDashboardAuthenticationHandler.SchemeName;
                    options.DefaultChallengeScheme = TestDashboardAuthenticationHandler.SchemeName;
                }).AddScheme<AuthenticationSchemeOptions, TestDashboardAuthenticationHandler>(
                    TestDashboardAuthenticationHandler.SchemeName,
                    _ => { });
                services.PostConfigure<AuthenticationOptions>(options =>
                    options.SchemeMap[NegotiateDefaults.AuthenticationScheme].HandlerType =
                        typeof(TestDashboardAuthenticationHandler));
            });
        });
    }

    public PolicyDbContext CreateContext() => new(options);

    public HttpClient CreateClient(
        string? sid = null,
        string? userName = null,
        WebApplicationFactory<Program>? factory = null)
    {
        var client = (factory ?? Factory).CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        if (sid is not null && userName is not null)
        {
            client.DefaultRequestHeaders.Add("X-Test-Sid", sid);
            client.DefaultRequestHeaders.Add("X-Test-User", userName);
        }

        return client;
    }

    public async Task<Guid> AddStaleClaimAsync()
    {
        using var db = CreateContext();
        var endpoint = new Endpoint
        {
            Id = Guid.NewGuid(),
            ComputerName = "HOST",
            FullyQualifiedDomainName = "host.example.test",
            LastSeenUtc = DateTime.UtcNow
        };
        var command = new RemediationCommand
        {
            Id = Guid.NewGuid(),
            EndpointId = endpoint.Id,
            ServiceName = "winlogbeat",
            AttributeName = "WinLogBeat.Status",
            ExpectedObservedValueJson = "\"Stopped\"",
            DesiredValueJson = "\"Running\"",
            BaselineReference = "test",
            Status = RemediationCommandStatus.Claimed,
            ApprovedBy = "DOMAIN\\admin",
            ApprovedAtUtc = DateTime.UtcNow.AddHours(-1),
            CreatedAtUtc = DateTime.UtcNow.AddHours(-1),
            EstimatedExecutionAtUtc = DateTime.UtcNow.AddMinutes(-45),
            ExpiresAtUtc = DateTime.UtcNow.AddHours(1),
            ClaimedAtUtc = DateTime.UtcNow.AddMinutes(-31)
        };
        db.Endpoints.Add(endpoint);
        db.RemediationCommands.Add(command);
        await db.SaveChangesAsync();
        return command.Id;
    }

    public RemediationService CreateRemediation(PolicyDbContext db)
    {
        var remediationOptions = new RemediationOptions(
            [new AllowedWindowsService("WinLogBeat", "winlogbeat")]);
        var policies = new AttributePolicyService(
            db,
            new BaselinePolicyStore(baselineDirectory),
            remediationOptions);
        return new RemediationService(db, policies, remediationOptions);
    }

    public async ValueTask DisposeAsync()
    {
        Factory.Dispose();
        await connection.DisposeAsync();
    }

    private static DashboardAccessAssignment Assignment(
        Guid id,
        string sid,
        string name,
        string role,
        DateTime now) =>
        new()
        {
            Id = id,
            Sid = sid,
            UserName = name,
            Role = role,
            CreatedAtUtc = now,
            CreatedBy = "test",
            UpdatedAtUtc = now,
            UpdatedBy = "test"
        };
}

public sealed class TestDashboardIdentityResolver : IDashboardIdentityResolver
{
    private readonly WindowsDashboardIdentityResolver current = new();

    public DashboardActor? GetCurrent(ClaimsPrincipal principal) => current.GetCurrent(principal);

    public DashboardAccount ResolveAccount(string? userName) =>
        string.Equals(userName, "DOMAIN\\newuser", StringComparison.OrdinalIgnoreCase)
            ? new DashboardAccount(DashboardTestEnvironment.NewUserSid, "DOMAIN\\newuser")
            : throw new DashboardRequestException(
                StatusCodes.Status400BadRequest,
                "The domain user could not be found.");
}

public sealed class TestDashboardAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "TestDashboard";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue("X-Test-Sid", out var sid) ||
            !Request.Headers.TryGetValue("X-Test-User", out var userName))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.Name, userName.ToString()), new Claim(ClaimTypes.PrimarySid, sid.ToString())],
            SchemeName);
        return Task.FromResult(AuthenticateResult.Success(
            new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }
}

public sealed class UnavailableDashboardAccessStore : IDashboardAccessStore
{
    public Task<string?> GetRoleAsync(string sid, CancellationToken cancellationToken) =>
        Task.FromException<string?>(new SqliteException("Simulated database outage.", 5));

    public Task<IReadOnlyList<DashboardAssignmentResponse>> ListAsync(CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<DashboardAssignmentResponse> AddAsync(
        DashboardAccount account, string? role, DashboardActor actor, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<DashboardAssignmentResponse> ChangeRoleAsync(
        Guid id, string? role, DashboardActor actor, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task RemoveAsync(Guid id, DashboardActor actor, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
}

public sealed class TestXmlRepository : IXmlRepository
{
    private readonly List<XElement> elements = [];

    public IReadOnlyCollection<XElement> GetAllElements()
    {
        lock (elements)
        {
            return elements.Select(item => new XElement(item)).ToArray();
        }
    }

    public void StoreElement(XElement element, string friendlyName)
    {
        lock (elements)
        {
            elements.Add(new XElement(element));
        }
    }
}

public sealed class WindowsFactAttribute : FactAttribute
{
    public WindowsFactAttribute()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip = "Requires Windows identity APIs.";
        }
    }
}

[CollectionDefinition("Protected configuration", DisableParallelization = true)]
public sealed class ProtectedConfigurationCollection
{
}

[Collection("Protected configuration")]
public sealed class DashboardProtectedConfigurationTests
{
    [Fact]
    public void ProtectedAccessModeOverridesTheEnvironmentSetting()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"dashboard-config-{Guid.NewGuid():N}");
        var file = Path.Combine(directory, "CentralPolicy__Dashboard__AccessMode");
        var originalPath = Environment.GetEnvironmentVariable("CENTRAL_POLICY_SECRETS_PATH");
        var originalMode = Environment.GetEnvironmentVariable("CentralPolicy__Dashboard__AccessMode");
        var originalToken = Environment.GetEnvironmentVariable("CentralPolicy__AgentToken");
        Directory.CreateDirectory(directory);

        try
        {
            File.WriteAllText(file, DashboardAccessModes.SqlRoles);
            Environment.SetEnvironmentVariable("CENTRAL_POLICY_SECRETS_PATH", directory);
            Environment.SetEnvironmentVariable(
                "CentralPolicy__Dashboard__AccessMode", DashboardAccessModes.LegacyAllowlist);
            Environment.SetEnvironmentVariable("CentralPolicy__AgentToken", "test-agent-token");

            using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
                builder.ConfigureTestServices(services =>
                {
                    var worker = services.Single(item =>
                        item.ServiceType == typeof(IHostedService) &&
                        item.ImplementationType == typeof(RemediationReconciliationWorker));
                    services.Remove(worker);
                }));

            var options = factory.Services.GetRequiredService<DashboardAccessOptions>();
            Assert.Equal(DashboardAccessModes.SqlRoles, options.Mode);
        }
        finally
        {
            Environment.SetEnvironmentVariable("CENTRAL_POLICY_SECRETS_PATH", originalPath);
            Environment.SetEnvironmentVariable("CentralPolicy__Dashboard__AccessMode", originalMode);
            Environment.SetEnvironmentVariable("CentralPolicy__AgentToken", originalToken);
            File.Delete(file);
            Directory.Delete(directory);
        }
    }
}
