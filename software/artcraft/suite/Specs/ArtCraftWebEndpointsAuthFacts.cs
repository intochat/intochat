using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Security.Claims;
using System.Text;
using ArtCraft.Software.Suite.Contracts;
using ArtCraft.Software.Suite.Internal;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Confinement;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ArtCraft.Software.Suite.Specs;

public sealed class ArtCraftWebEndpointsAuthFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTimeOffset FixedTime = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ProtectedArtCraftRoutes_RequireIntoChatPolicyAndDisallowAnonymous()
    {
        var tempRoot = CreateTempDir();
        try
        {
            await using var app = await StartArtCraftAppAsync(tempRoot);
            var dataSources = app.Services.GetRequiredService<IEnumerable<EndpointDataSource>>();
            var endpoints = dataSources
                .SelectMany(static ds => ds.Endpoints)
                .OfType<RouteEndpoint>()
                .ToArray();

            string[] protectedPatterns =
            [
                "/artcraft/{studioId}/bridge",
                "/api/artcraft/leased-file",
                "/api/artcraft/lease-folder",
                "/brains/{brainId}/workspace-files/{**relPath}",
            ];

            foreach (var pattern in protectedPatterns)
            {
                var matching = endpoints
                    .Where(e => string.Equals(e.RoutePattern.RawText, pattern, StringComparison.Ordinal))
                    .ToArray();
                Assert.NotEmpty(matching);
                foreach (var endpoint in matching)
                {
                    Assert.Null(endpoint.Metadata.GetMetadata<IAllowAnonymous>());
                    Assert.Null(endpoint.Metadata.GetMetadata<OptionalSessionMetadata>());
                    var authorize = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>();
                    Assert.Contains(authorize, static a => string.Equals(a.Policy, "IntoChatOS.Policy", StringComparison.Ordinal));
                }
            }
        }
        finally
        {
            DeleteTempDir(tempRoot);
        }
    }

    [Fact]
    public async Task UnauthenticatedRequests_Return401AcrossAllProtectedArtCraftRoutes()
    {
        var tempRoot = CreateTempDir();
        try
        {
            var leaseFolder = Path.Combine(tempRoot, "leased");
            Directory.CreateDirectory(leaseFolder);
            var leasedFile = Path.Combine(leaseFolder, "sheet.xlsx");
            await File.WriteAllTextAsync(leasedFile, "data", Ct);

            await using var app = await StartArtCraftAppAsync(tempRoot);
            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

            using (var res = await client.GetAsync("/brains/alice/workspace-files/note.txt", Ct))
            {
                Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
            }

            using (var res = await client.PutAsync("/brains/alice/workspace-files/note.txt", new StringContent("hi"), Ct))
            {
                Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
            }

            using (var res = await client.GetAsync($"/api/artcraft/leased-file?brain=alice&studio=gridcraft&path={Uri.EscapeDataString(leasedFile)}", Ct))
            {
                Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
            }

            using (var res = await client.PutAsync($"/api/artcraft/leased-file?brain=alice&studio=gridcraft&path={Uri.EscapeDataString(leasedFile)}", new ByteArrayContent([1, 2, 3]), Ct))
            {
                Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
            }

            using (var res = await client.PostAsJsonAsync("/api/artcraft/lease-folder", new ArtCraftLeaseFolderRequest("alice", leaseFolder), ArtCraftBridgeJsonContext.Default.ArtCraftLeaseFolderRequest, Ct))
            {
                Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
            }

            using (var res = await client.GetAsync("/artcraft/gridcraft/bridge?brain=alice", Ct))
            {
                Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
            }

            using var ws = new ClientWebSocket();
            var wsUri = ToWebSocketUri(app.Urls.First(), "/artcraft/gridcraft/bridge?brain=alice");
            await Assert.ThrowsAsync<WebSocketException>(() => ws.ConnectAsync(wsUri, Ct));
        }
        finally
        {
            DeleteTempDir(tempRoot);
        }
    }

    [Fact]
    public async Task CrossBrainNonMember_Returns403AcrossAllProtectedArtCraftRoutes()
    {
        var tempRoot = CreateTempDir();
        try
        {
            var leaseFolder = Path.Combine(tempRoot, "leased");
            Directory.CreateDirectory(leaseFolder);
            var leasedFile = Path.Combine(leaseFolder, "secret.xlsx");
            await File.WriteAllTextAsync(leasedFile, "bob-secret", Ct);

            var leaseBroker = new StubLeaseBroker();
            await using var app = await StartArtCraftAppAsync(tempRoot, leaseBroker);
            using var client = await CreateSignedInClientAsync(app, "alice");

            using (var res = await client.GetAsync("/brains/bob/workspace-files/secret.txt", Ct))
            {
                Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
            }

            using (var res = await client.PutAsync("/brains/bob/workspace-files/secret.txt", new StringContent("tampered"), Ct))
            {
                Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
            }

            using (var res = await client.GetAsync($"/api/artcraft/leased-file?brain=bob&studio=gridcraft&path={Uri.EscapeDataString(leasedFile)}", Ct))
            {
                Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
            }

            using (var res = await client.PutAsync($"/api/artcraft/leased-file?brain=bob&studio=gridcraft&path={Uri.EscapeDataString(leasedFile)}", new ByteArrayContent([9, 9]), Ct))
            {
                Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
            }

            using (var res = await client.PostAsJsonAsync("/api/artcraft/lease-folder", new ArtCraftLeaseFolderRequest("bob", leaseFolder), ArtCraftBridgeJsonContext.Default.ArtCraftLeaseFolderRequest, Ct))
            {
                Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
            }

            using (var res = await client.GetAsync("/artcraft/gridcraft/bridge?brain=bob", Ct))
            {
                Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
            }

            Assert.Empty(leaseBroker.AllowedRoots);
            Assert.False(File.Exists(Path.Combine(tempRoot, "bob", "secret.txt")));
        }
        finally
        {
            DeleteTempDir(tempRoot);
        }
    }

    [Fact]
    public async Task AuthorizedBrainMember_SucceedsAcrossArtCraftRoutes()
    {
        var tempRoot = CreateTempDir();
        try
        {
            var leaseFolder = Path.Combine(tempRoot, "leased");
            Directory.CreateDirectory(leaseFolder);
            var leasedFile = Path.Combine(leaseFolder, "book.xlsx");
            await File.WriteAllTextAsync(leasedFile, "initial-content", Ct);

            var leaseBroker = new StubLeaseBroker();
            await using var app = await StartArtCraftAppAsync(tempRoot, leaseBroker);
            var cookies = new CookieContainer();
            using var client = await CreateSignedInClientAsync(app, "alice", cookies);

            using (var putWs = await client.PutAsync("/brains/alice/workspace-files/note.txt", new StringContent("hello-alice", Encoding.UTF8), Ct))
            {
                Assert.Equal(HttpStatusCode.OK, putWs.StatusCode);
            }

            using (var getWs = await client.GetAsync("/brains/alice/workspace-files/note.txt", Ct))
            {
                Assert.Equal(HttpStatusCode.OK, getWs.StatusCode);
                Assert.Equal("hello-alice", await getWs.Content.ReadAsStringAsync(Ct));
            }

            using (var leaseRes = await client.PostAsJsonAsync("/api/artcraft/lease-folder", new ArtCraftLeaseFolderRequest("alice", leaseFolder), ArtCraftBridgeJsonContext.Default.ArtCraftLeaseFolderRequest, Ct))
            {
                Assert.Equal(HttpStatusCode.OK, leaseRes.StatusCode);
            }

            Assert.Contains(leaseBroker.AllowedRoots, static r => r.Brain == new BrainId("alice"));

            using (var getLeased = await client.GetAsync($"/api/artcraft/leased-file?brain=alice&studio=gridcraft&path={Uri.EscapeDataString(leasedFile)}", Ct))
            {
                Assert.Equal(HttpStatusCode.OK, getLeased.StatusCode);
                Assert.Equal("initial-content", await getLeased.Content.ReadAsStringAsync(Ct));
            }

            using (var putLeased = await client.PutAsync($"/api/artcraft/leased-file?brain=alice&studio=gridcraft&path={Uri.EscapeDataString(leasedFile)}", new ByteArrayContent(Encoding.UTF8.GetBytes("updated-content")), Ct))
            {
                Assert.Equal(HttpStatusCode.OK, putLeased.StatusCode);
            }

            var hub = app.Services.GetRequiredService<StudioBridgeHub>();
            using var ws = new ClientWebSocket();
            ws.Options.Cookies = cookies;
            var wsUri = ToWebSocketUri(app.Urls.First(), "/artcraft/gridcraft/bridge?brain=alice");
            await ws.ConnectAsync(wsUri, Ct);
            Assert.Equal(WebSocketState.Open, ws.State);
            Assert.True(hub.HasActiveSession(new BrainId("alice"), "gridcraft"));
            await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "done", Ct);
        }
        finally
        {
            DeleteTempDir(tempRoot);
        }
    }

    [Fact]
    public async Task InvalidBrainId_Returns400BadRequest_AndStaticHostShellRemainsAccessible()
    {
        var tempRoot = CreateTempDir();
        try
        {
            await using var app = await StartArtCraftAppAsync(tempRoot);
            using var anon = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
            using (var shell = await anon.GetAsync("/artcraft/gridcraft/host.html", Ct))
            {
                Assert.Equal(HttpStatusCode.OK, shell.StatusCode);
            }

            using var authed = await CreateSignedInClientAsync(app, "alice");
            using (var badBridge = await authed.GetAsync("/artcraft/gridcraft/bridge?brain=bad%2Fbrain", Ct))
            {
                Assert.Equal(HttpStatusCode.BadRequest, badBridge.StatusCode);
            }

            using var badLeased = await authed.GetAsync("/api/artcraft/leased-file?brain=bad%2Fbrain&studio=gridcraft&path=book.xlsx", Ct);
            Assert.Equal(HttpStatusCode.BadRequest, badLeased.StatusCode);
        }
        finally
        {
            DeleteTempDir(tempRoot);
        }
    }

    private static async Task<HttpClient> CreateSignedInClientAsync(WebApplication app, string principal, CookieContainer? cookies = null)
    {
        var jar = cookies ?? new CookieContainer();
        var handler = new HttpClientHandler { CookieContainer = jar, UseCookies = true };
        var client = new HttpClient(handler) { BaseAddress = new Uri(app.Urls.First()) };
        using var signIn = await client.PostAsync($"/test-signin/{Uri.EscapeDataString(principal)}", content: null, Ct);
        Assert.Equal(HttpStatusCode.OK, signIn.StatusCode);
        return client;
    }

    private static Uri ToWebSocketUri(string httpBaseUrl, string pathAndQuery)
    {
        var httpUri = new Uri(new Uri(httpBaseUrl), pathAndQuery);
        var builder = new UriBuilder(httpUri) { Scheme = "ws" };
        return builder.Uri;
    }

    private static async Task<WebApplication> StartArtCraftAppAsync(string workspaceRoot, StubLeaseBroker? leaseBroker = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Production",
            ApplicationName = typeof(ArtCraftWebEndpointsAuthFacts).Assembly.GetName().Name,
            ContentRootPath = Path.GetTempPath(),
        });
        builder.WebHost.UseSetting(WebHostDefaults.PreventHostingStartupKey, "true");
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["IntoChatOS:Software:artcraft:suite:HostWorkspaceRoot"] = workspaceRoot,
        });

        builder.Services
            .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options =>
            {
                options.Events.OnRedirectToLogin = ctx =>
                {
                    ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return Task.CompletedTask;
                };
                options.Events.OnRedirectToAccessDenied = ctx =>
                {
                    ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return Task.CompletedTask;
                };
            });
        builder.Services.AddAuthorizationBuilder().AddPolicy("IntoChatOS.Policy", policy =>
        {
            policy.AddAuthenticationSchemes(CookieAuthenticationDefaults.AuthenticationScheme);
            policy.RequireAuthenticatedUser();
        });

        builder.Services.AddSingleton<IBrainAccess>(new StubBrainAccess());
        builder.Services.AddSingleton<IStorageMounts>(new EmptyStorageMounts());
        builder.Services.AddSingleton<INeuronProxies>(new StubNeuronProxies());
        builder.Services.AddSingleton<ILocalFolderLeaseBroker>(leaseBroker ?? new StubLeaseBroker());
        ArtCraftSuiteSoftware.ConfigureServices(builder.Services, builder.Configuration);

        var app = builder.Build();
        app.UseWebSockets();
        app.UseAuthentication();
        app.UseAuthorization();

        app.MapPost("/test-signin/{principal}", async (string principal, HttpContext ctx) =>
        {
            var identity = new ClaimsIdentity(
            [
                new Claim(SessionClaims.Principal, principal),
                new Claim(SessionClaims.Account, principal),
                new Claim(SessionClaims.Brain, principal),
            ], CookieAuthenticationDefaults.AuthenticationScheme);
            await ctx.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity)).ConfigureAwait(false);
            return Results.Ok();
        }).AllowAnonymous();

        foreach (var module in app.Services.GetServices<IHttpModule>())
        {
            module.Configure(app);
        }

        await app.StartAsync(Ct);
        return app;
    }

    private static string CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "intochat-artcraft-auth-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void DeleteTempDir(string dir)
    {
        if (Directory.Exists(dir))
        {
            try { Directory.Delete(dir, recursive: true); }
            catch (IOException) { }
        }
    }

    private sealed class StubBrainAccess : IBrainAccess
    {
        public ValueTask<Member?> MemberAsync(string principalId, string accountId, string brainId, CancellationToken cancellationToken = default)
        {
            if (string.Equals(principalId, brainId, StringComparison.Ordinal))
            {
                return ValueTask.FromResult<Member?>(new Member
                {
                    PrincipalId = principalId,
                    AccountId = accountId,
                    BrainId = brainId,
                    Role = MemberRole.Owner,
                    DisplayName = principalId,
                    JoinedAt = FixedTime,
                });
            }

            return ValueTask.FromResult<Member?>(null);
        }
    }

    private sealed class StubLeaseBroker : ILocalFolderLeaseBroker
    {
        public List<(BrainId Brain, string Folder)> AllowedRoots { get; } = [];

        public Task<string[]> ListRootsAsync(BrainId brain, CancellationToken ct = default)
            => Task.FromResult(AllowedRoots.Where(r => r.Brain == brain).Select(r => r.Folder).ToArray());

        public Task AllowRootAsync(BrainId brain, string folderPath, CancellationToken ct = default)
        {
            AllowedRoots.Add((brain, folderPath));
            return Task.CompletedTask;
        }

        public Task RevokeRootAsync(BrainId brain, string folderPath, CancellationToken ct = default) => Task.CompletedTask;

        public Task GrantSessionLeaseAsync(BrainId brain, string conversationId, string path, bool readOnly = false, CancellationToken ct = default) => Task.CompletedTask;

        public Task<string> AuthorizePathAsync(BrainId brain, string? conversationId, string path, bool writeAccess, CancellationToken ct = default)
            => Task.FromResult(Path.GetFullPath(path));
    }

    private sealed class EmptyStorageMounts : IStorageMounts
    {
        public Task<IReadOnlyList<StorageMount>> ListAsync(BrainId brain, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<StorageMount>>([]);
    }

    private sealed class StubNeuronProxies : INeuronProxies
    {
        private readonly StubArtCraftStudio _studio = new();

        public T Get<T>(NeuronId id) where T : class => (_studio as T) ?? throw new NotSupportedException(typeof(T).Name);
    }

    private sealed class StubArtCraftStudio : IArtCraftStudio
    {
        public Task<StudioSnapshot> OpenDocumentAsync(StorageRef documentRef, CancellationToken ct = default)
            => Task.FromResult(new StudioSnapshot("gridcraft", documentRef, 1, FixedTime, 0));

        public Task<StudioSaveResult> SaveLeasedDocumentAsync(string filePath, byte[] bytes, string? saveId = null, bool saveAs = false, CancellationToken ct = default)
            => Task.FromResult(new StudioSaveResult(true, "gridcraft", filePath, bytes.Length, "cid-1", 2, saveId));

        public Task<StudioToolResult> InvokeToolAsync(string tool, StorageRef documentRef, string paramsJson = "{}", CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<StudioSnapshot> ReadStateAsync(CancellationToken ct = default)
            => Task.FromResult(new StudioSnapshot("gridcraft", null, 1, FixedTime, 0));

        public Task Fire(Impulse<Signal> impulse) => Task.CompletedTask;

        public IAsyncEnumerable<Impulse<Signal>> Propagate(Impulse<Signal> impulse, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task Connect(SynapseEdge synapse, CancellationToken ct = default) => Task.CompletedTask;

        public Task Disconnect(SynapseId id, CancellationToken ct = default) => Task.CompletedTask;

        public ValueTask<SynapseEdge[]> Synapses() => ValueTask.FromResult<SynapseEdge[]>([]);

        public Task Reinforce(CauseId cause, Outcome outcome, CancellationToken ct = default) => Task.CompletedTask;
    }
}
