using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using IntoChat.Capabilities.Identity;
using IntoChat.Identity.Accounts;
using IntoChat.Kernel.Hosting;
using IntoChat.OS.Supervisor.Updates;
using IntoChat.Release.Distribution;
using IntoChat.Sdk.Cloud.Boot;
using IntoChat.Sdk.Identity;
using IntoChat.Updates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Velopack.Sources;

namespace IntoChat.Tests.Unit.Contexts.Release;

public sealed class VelopackAppUpdaterFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void ResolveUpdateSource_UsesSimpleWebSourceWhenOverrideUrlProvided()
    {
        var source = VelopackAppUpdater.ResolveUpdateSource("http://127.0.0.1:18991/", "stable");
        Assert.IsType<SimpleWebSource>(source);
    }

    [Fact]
    public void ResolveUpdateSource_DefaultsToGithubSource()
    {
        var source = VelopackAppUpdater.ResolveUpdateSource(null, "stable");
        Assert.IsType<GithubSource>(source);
    }

    [Fact]
    public void ResolveRidChannel_ReturnsNonEmptyRidToken()
    {
        var channel = VelopackAppUpdater.ResolveRidChannel();
        Assert.Contains("-", channel, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Updater_UninstalledMode_ReportsNotInstalledAndTogglesAutoUpdates()
    {
        await using var updater = new VelopackAppUpdater(createManager: false);
        Assert.Equal(AppUpdatePhase.NotInstalled, updater.CurrentStatus.Phase);
        Assert.True(updater.CurrentStatus.AutoUpdatesEnabled);

        var paused = updater.SetAutoUpdates(false);
        Assert.False(paused.AutoUpdatesEnabled);

        var checkedStatus = await updater.CheckForUpdatesAsync(Ct);
        Assert.Equal(AppUpdatePhase.NotInstalled, checkedStatus.Phase);
    }

    [Theory]
    [InlineData(null, "secret-token", false)]
    [InlineData("", "secret-token", false)]
    [InlineData("secret-token", null, false)]
    [InlineData("secret-token", "", false)]
    [InlineData("short", "secret-token", false)]
    [InlineData("secret-tokeN", "secret-token", false)]
    [InlineData("secret-token", "secret-token", true)]
    public void IsValidIpcToken_ValidatesNonEmptyConstantTimeMatch(string? provided, string? expected, bool expectedValid)
    {
        Assert.Equal(expectedValid, VelopackAppUpdater.IsValidIpcToken(provided, expected));
    }

    [Fact]
    public async Task LoopbackIpcServer_EnforcesConstantTimeTokenAuth()
    {
        await using var updater = new VelopackAppUpdater(createManager: false);
        var (url, token) = updater.StartLoopbackIpcServer("secret-updater-token-123");

        using var http = new HttpClient();
        using var unauthResp = await http.GetAsync($"{url}/status", Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthResp.StatusCode);

        using var emptyReq = new HttpRequestMessage(HttpMethod.Get, $"{url}/status");
        emptyReq.Headers.TryAddWithoutValidation(VelopackAppUpdater.UpdaterTokenHeaderName, string.Empty);
        using var emptyResp = await http.SendAsync(emptyReq, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, emptyResp.StatusCode);

        using var wrongReq = new HttpRequestMessage(HttpMethod.Get, $"{url}/status");
        wrongReq.Headers.Add(VelopackAppUpdater.UpdaterTokenHeaderName, "wrong-token");
        using var wrongResp = await http.SendAsync(wrongReq, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, wrongResp.StatusCode);

        using var validReq = new HttpRequestMessage(HttpMethod.Get, $"{url}/status");
        validReq.Headers.Add(VelopackAppUpdater.UpdaterTokenHeaderName, token);
        using var validResp = await http.SendAsync(validReq, Ct);
        Assert.Equal(HttpStatusCode.OK, validResp.StatusCode);
    }

    [Fact]
    public async Task UpdaterEndpoints_RejectUnauthenticatedRequestsAcrossAllRoutes()
    {
        var proof = new PresenceProofValidator(RandomNumberGenerator.GetBytes(PresenceProof.SecretByteCount));
        var updater = new StubAppUpdater();
        await using var app = await StartUpdaterEndpointsAppAsync(IdentityPosture.Open, updater, proof);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        foreach (var req in CreateAllUpdaterRequests())
        {
            using (req)
            using (var resp = await client.SendAsync(req, Ct))
            {
                Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
            }
        }

        Assert.Equal(0, updater.CallCount);
    }

    [Fact]
    public async Task UpdaterEndpoints_OpenPosture_AllowsValidPresenceProofAcrossAllRoutes()
    {
        var proof = new PresenceProofValidator(RandomNumberGenerator.GetBytes(PresenceProof.SecretByteCount));
        var updater = new StubAppUpdater();
        await using var app = await StartUpdaterEndpointsAppAsync(IdentityPosture.Open, updater, proof);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        foreach (var req in CreateAllUpdaterRequests())
        {
            using (req)
            {
                req.Headers.TryAddWithoutValidation(PresenceProof.HeaderName, proof.Token);
                using var resp = await client.SendAsync(req, Ct);
                Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            }
        }

        Assert.Equal(4, updater.CallCount);
    }

    [Fact]
    public async Task UpdaterEndpoints_SecuredPosture_FailsClosedForPresenceProofAndAllowsAuthenticatedCaller()
    {
        var proof = new PresenceProofValidator(RandomNumberGenerator.GetBytes(PresenceProof.SecretByteCount));
        var updater = new StubAppUpdater();
        const string username = "owner";
        const string password = "test-updater-password-123";
        await using var app = await StartUpdaterEndpointsAppAsync(
            IdentityPosture.Secured,
            updater,
            proof,
            basicUsername: username,
            basicPassword: password);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        foreach (var req in CreateAllUpdaterRequests())
        {
            using (req)
            {
                req.Headers.TryAddWithoutValidation(PresenceProof.HeaderName, proof.Token);
                using var resp = await client.SendAsync(req, Ct);
                Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
            }
        }

        Assert.Equal(0, updater.CallCount);

        var basicValue = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{username}:{password}"));
        foreach (var req in CreateAllUpdaterRequests())
        {
            using (req)
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Basic", basicValue);
                using var resp = await client.SendAsync(req, Ct);
                Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            }
        }

        Assert.Equal(4, updater.CallCount);
    }

    [Fact]
    public async Task MacOsUpdateScript_WaitsForThePhaseAsTheStatusRouteWritesIt()
    {
        var proof = new PresenceProofValidator(RandomNumberGenerator.GetBytes(PresenceProof.SecretByteCount));
        var updater = new StubAppUpdater(AppUpdatePhase.ReadyToApply);
        await using var app = await StartUpdaterEndpointsAppAsync(IdentityPosture.Open, updater, proof);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
        client.DefaultRequestHeaders.Add(PresenceProof.HeaderName, proof.Token);
        var status = await client.GetStringAsync("/api/os/updates/status", Ct);

        var script = await File.ReadAllTextAsync(Path.Combine(DistributionOptions.FindRepoRoot(), "eng", "verify-macos-update.sh"), Ct);
        var awaited = Assert.Single(Regex.Matches(script, "grep -q '(?<text>\"phase\"[^']*)'")).Groups["text"].Value;

        Assert.Contains(awaited, status, StringComparison.Ordinal);
    }

    private static HttpRequestMessage[] CreateAllUpdaterRequests()
        =>
        [
            new HttpRequestMessage(HttpMethod.Get, "/api/os/updates/status"),
            new HttpRequestMessage(HttpMethod.Post, "/api/os/updates/check"),
            new HttpRequestMessage(HttpMethod.Post, "/api/os/updates/apply")
            {
                Content = JsonContent.Create(new ApplyUpdateRequest(Restart: false), AppUpdateJsonContext.Default.ApplyUpdateRequest),
            },
            new HttpRequestMessage(HttpMethod.Post, "/api/os/updates/auto-updates")
            {
                Content = JsonContent.Create(new SetAutoUpdatesRequest(Enabled: false), AppUpdateJsonContext.Default.SetAutoUpdatesRequest),
            },
        ];

    private static async Task<WebApplication> StartUpdaterEndpointsAppAsync(
        IdentityPosture posture,
        IAppUpdater updater,
        IPresenceProof proof,
        string? basicUsername = null,
        string? basicPassword = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Production",
            ApplicationName = typeof(VelopackAppUpdaterFacts).Assembly.GetName().Name,
            ContentRootPath = Path.GetTempPath(),
        });
        builder.WebHost.UseSetting(WebHostDefaults.PreventHostingStartupKey, "true");
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        var settings = new Dictionary<string, string?>
        {
            [AuthKeys.Posture] = posture.ToString(),
        };
        if (basicUsername is not null && basicPassword is not null)
        {
            settings[AuthKeys.Username] = basicUsername;
            settings[AuthKeys.Password] = basicPassword;
        }

        builder.Configuration.AddInMemoryCollection(settings);
        builder.Services.AddSingleton(proof);
        builder.Services.AddSingleton(updater);
        builder.Services.AddIdentity();
        builder.Services.AddSingleton(IntoChat.Tests.TestEdge.Authority);

        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseAccountSession();
        app.MapAppUpdaterEndpoints();

        await app.StartAsync(Ct);
        return app;
    }

    private sealed class StubAppUpdater(AppUpdatePhase statusPhase = AppUpdatePhase.UpToDate) : IAppUpdater
    {
        private int _callCount;

        public int CallCount => Volatile.Read(ref _callCount);

        public Task<AppUpdateStatus> GetStatusAsync(CancellationToken ct = default)
        {
            Interlocked.Increment(ref _callCount);
            return Task.FromResult(new AppUpdateStatus(statusPhase, "1.0.0", AutoUpdatesEnabled: true));
        }

        public Task<AppUpdateStatus> CheckForUpdatesAsync(CancellationToken ct = default)
        {
            Interlocked.Increment(ref _callCount);
            return Task.FromResult(new AppUpdateStatus(AppUpdatePhase.UpToDate, "1.0.0", AutoUpdatesEnabled: true));
        }

        public Task<AppUpdateStatus> ApplyUpdateAsync(bool restart = true, CancellationToken ct = default)
        {
            Interlocked.Increment(ref _callCount);
            return Task.FromResult(new AppUpdateStatus(AppUpdatePhase.Applying, "1.0.0", AutoUpdatesEnabled: true));
        }

        public Task<AppUpdateStatus> SetAutoUpdatesAsync(bool enabled, CancellationToken ct = default)
        {
            Interlocked.Increment(ref _callCount);
            return Task.FromResult(new AppUpdateStatus(AppUpdatePhase.UpToDate, "1.0.0", AutoUpdatesEnabled: enabled));
        }
    }
}
