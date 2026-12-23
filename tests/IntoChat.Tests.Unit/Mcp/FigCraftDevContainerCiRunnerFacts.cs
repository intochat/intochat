using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using IntoChat.Capabilities.Identity;
using IntoChat.Neurons;
using IntoChat.Testing;
using IntoChat.CiRunners;
using IntoChat.Boot.Contracts;
using IntoChat.Kernel.Mcp;
using IntoChat.Kernel.Mcp.Tools;
using IntoChat.Modules.Identity.Accounts;
using IntoChat.Modules.Identity.Edge;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;

namespace IntoChat.Tests.Unit.Mcp;

public sealed class FigCraftDevContainerCiRunnerFacts
{
    private static readonly BrainId OwnerBrain = new("owner");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CiRunnerTools_Supports_Status_Logs_Dispatch_And_AuthGate()
    {
        await using var os = TestHost.Local(o => o.DefaultBrain = OwnerBrain);
        os.Register<FakeCiRunnerPoolNeuron>();
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        var (ownerCaller, ownerHttp) = CreateMcpCaller(os, isGuest: false);
        var tools = new CiRunnerTools(os.Proxies, ownerCaller, NullLogger<CiRunnerTools>.Instance, ownerHttp);

        var statusRes = await tools.Status(includeDoctor: true, cancellationToken: Ct);
        Assert.False(statusRes.IsError ?? false, GetText(statusRes));
        Assert.Contains("sysbox", GetText(statusRes), StringComparison.Ordinal);
        Assert.Contains("doctor-ok", GetText(statusRes), StringComparison.Ordinal);

        var logsRes = await tools.Logs("pod-1", tailLines: 50, cancellationToken: Ct);
        Assert.False(logsRes.IsError ?? false, GetText(logsRes));
        Assert.Contains("log-line-for-pod-1", GetText(logsRes), StringComparison.Ordinal);

        var dispatchRes = await tools.Dispatch("hanzhad/intochat", "nightly-e2e.yaml", tier: "mega", resumeIfPaused: true, cancellationToken: Ct);
        Assert.False(dispatchRes.IsError ?? false, GetText(dispatchRes));
        var dispatchText = GetText(dispatchRes);
        Assert.Contains("\"dispatched\":true", dispatchText, StringComparison.Ordinal);
        Assert.Contains("\"mega\"", dispatchText, StringComparison.Ordinal);

        // Guest rejection
        var (guestCaller, guestHttp) = CreateMcpCaller(os, isGuest: true);
        var guestTools = new CiRunnerTools(os.Proxies, guestCaller, NullLogger<CiRunnerTools>.Instance, guestHttp);
        var denied = await guestTools.Status(cancellationToken: Ct);
        Assert.True(denied.IsError ?? false);
        Assert.Contains("UnauthorizedAccessException", GetText(denied), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CiRunnerTools_Dispatch_ReturnsNotDispatched_WhenTierMissingOrZeroConfiguredSlots()
    {
        await using var os = TestHost.Local(o => o.DefaultBrain = OwnerBrain);
        os.Register<FakeZeroAndMissingTierCiRunnerPoolNeuron>();
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        var (ownerCaller, ownerHttp) = CreateMcpCaller(os, isGuest: false);
        var tools = new CiRunnerTools(os.Proxies, ownerCaller, NullLogger<CiRunnerTools>.Instance, ownerHttp);

        // Tier present with 0 configured slots
        var zeroRes = await tools.Dispatch("hanzhad/intochat", "ci.yaml", tier: "big", resumeIfPaused: true, cancellationToken: Ct);
        Assert.False(zeroRes.IsError ?? false, GetText(zeroRes));
        using (var doc = JsonDocument.Parse(GetText(zeroRes)))
        {
            Assert.False(doc.RootElement.GetProperty("dispatched").GetBoolean());
            Assert.Equal(0, doc.RootElement.GetProperty("configuredSlots").GetInt32());
            Assert.Contains("no configured slots", doc.RootElement.GetProperty("message").GetString(), StringComparison.OrdinalIgnoreCase);
        }

        // Tier missing from snapshot (budget is null)
        var missingRes = await tools.Dispatch("hanzhad/intochat", "nightly.yaml", tier: "mega", resumeIfPaused: true, cancellationToken: Ct);
        Assert.False(missingRes.IsError ?? false, GetText(missingRes));
        using (var doc = JsonDocument.Parse(GetText(missingRes)))
        {
            Assert.False(doc.RootElement.GetProperty("dispatched").GetBoolean());
            Assert.Equal(0, doc.RootElement.GetProperty("configuredSlots").GetInt32());
            Assert.Contains("no configured slots", doc.RootElement.GetProperty("message").GetString(), StringComparison.OrdinalIgnoreCase);
        }
    }

    private static string GetText(CallToolResult result)
        => result.Content.OfType<TextContentBlock>().FirstOrDefault()?.Text ?? string.Empty;

    private static (McpCaller Caller, IHttpContextAccessor Http) CreateMcpCaller(TestHost os, bool isGuest)
    {
        var proof = new PresenceProofValidator(RandomNumberGenerator.GetBytes(32));
        var services = new ServiceCollection()
            .AddSingleton<IPresenceProof>(proof)
            .AddSingleton(os.Edge)
            .BuildServiceProvider();

        var ctx = new DefaultHttpContext { RequestServices = services };
        ctx.Connection.RemoteIpAddress = IPAddress.Loopback;

        AuthOptions auth;
        if (isGuest)
        {
            ctx.User = AccountSession.SessionUser(os.Edge.Person("guest-1", "guest-1", new BrainId("guest-1")));
            auth = new AuthOptions { Posture = IdentityPosture.Secured };
        }
        else
        {
            ctx.Request.Headers[PresenceProof.HeaderName] = proof.Token;
            auth = new AuthOptions { Posture = IdentityPosture.Open };
            CallerSession.Set(ctx, new CallerSession(os.Edge.Person("owner", "owner", OwnerBrain), CallerProofKinds.Presence));
        }

        var accessor = new HttpContextAccessor { HttpContext = ctx };
        var caller = new McpCaller(accessor, Options.Create(auth), os, os.Edge);
        return (caller, accessor);
    }

    [Neuron(ICiRunnerPool.ModuleId)]
    private sealed class FakeCiRunnerPoolNeuron : Neuron, ICiRunnerPool
    {
        private bool _paused = true;
        private string[] _repos = [];

        public Task<CiRunnerPoolSnapshot> Status(CancellationToken ct = default)
            => Task.FromResult(Snapshot());

        public Task<string> DoctorJson(CancellationToken ct = default)
            => Task.FromResult("{\"status\":\"doctor-ok\"}");

        public Task<string> ReadJobLogs(string podOrJobId, int tailLines = 200, CancellationToken ct = default)
            => Task.FromResult($"log-line-for-{podOrJobId} (tail={tailLines})");

        public Task<CiRunnerPoolSnapshot> ConfigureRepositories(string[] repositories, CancellationToken ct = default)
        {
            _repos = repositories;
            return Task.FromResult(Snapshot());
        }

        public Task<CiRunnerPoolSnapshot> Pause(string? reason = null, CancellationToken ct = default)
        {
            _paused = true;
            return Task.FromResult(Snapshot());
        }

        public Task<CiRunnerPoolSnapshot> Resume(CancellationToken ct = default)
        {
            _paused = false;
            return Task.FromResult(Snapshot());
        }

        public Task<bool> TriggerGuiUnlock(CancellationToken ct = default)
            => Task.FromResult(true);

        private CiRunnerPoolSnapshot Snapshot()
            => new(
                SchemaVersion: 1,
                DaemonReachable: true,
                Paused: _paused,
                TokenUnlockedInRam: true,
                IsolationBackend: "sysbox",
                CacheBytes: 1024,
                MemoryAvailableMiB: 16384,
                LoadAverage1m: 0.5,
                MonitoredRepositories: _repos,
                Tiers:
                [
                    new CiRunnerTierBudget(CiRunnerSlotTier.Little, 4, 0, 0, 2048),
                    new CiRunnerTierBudget(CiRunnerSlotTier.Big, 2, 0, 0, 8192),
                    new CiRunnerTierBudget(CiRunnerSlotTier.Mega, 1, 0, 0, 16384),
                ],
                Pods: []);
    }

    [Neuron(ICiRunnerPool.ModuleId)]
    private sealed class FakeZeroAndMissingTierCiRunnerPoolNeuron : Neuron, ICiRunnerPool
    {
        private string[] _repos = [];

        public Task<CiRunnerPoolSnapshot> Status(CancellationToken ct = default)
            => Task.FromResult(Snapshot());

        public Task<string> DoctorJson(CancellationToken ct = default)
            => Task.FromResult("{\"status\":\"doctor-ok\"}");

        public Task<string> ReadJobLogs(string podOrJobId, int tailLines = 200, CancellationToken ct = default)
            => Task.FromResult(string.Empty);

        public Task<CiRunnerPoolSnapshot> ConfigureRepositories(string[] repositories, CancellationToken ct = default)
        {
            _repos = repositories;
            return Task.FromResult(Snapshot());
        }

        public Task<CiRunnerPoolSnapshot> Pause(string? reason = null, CancellationToken ct = default)
            => Task.FromResult(Snapshot());

        public Task<CiRunnerPoolSnapshot> Resume(CancellationToken ct = default)
            => Task.FromResult(Snapshot());

        public Task<bool> TriggerGuiUnlock(CancellationToken ct = default)
            => Task.FromResult(true);

        private CiRunnerPoolSnapshot Snapshot()
            => new(
                SchemaVersion: 1,
                DaemonReachable: true,
                Paused: false,
                TokenUnlockedInRam: true,
                IsolationBackend: "sysbox",
                CacheBytes: 1024,
                MemoryAvailableMiB: 16384,
                LoadAverage1m: 0.5,
                MonitoredRepositories: _repos,
                Tiers:
                [
                    new CiRunnerTierBudget(CiRunnerSlotTier.Big, 0, 0, 0, 8192),
                ],
                Pods: []);
    }
}
