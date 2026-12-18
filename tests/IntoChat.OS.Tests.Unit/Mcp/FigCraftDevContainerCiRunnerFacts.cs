using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using IntoChat.CiRunners;
using IntoChat.OS.Boot.Contracts;
using IntoChat.OS.Kernel.Mcp;
using IntoChat.OS.Kernel.Mcp.Tools;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Identity.Edge;
using IntoChat.OS.Modules.Workspace.DevBox;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;

namespace IntoChat.OS.Tests.Unit.Mcp;

public sealed class FigCraftDevContainerCiRunnerFacts
{
    private static readonly BrainId OwnerBrain = new("owner");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void NativeFigCraftEngine_Supports_FrameClone_LayoutSet_StyleSet_And_ComponentInstantiate()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "figcraft-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var docPath = Path.Combine(tempDir, "sample.figcraft");
            CreateSampleFigCraftArchive(docPath);

            var engine = new NativeFigCraftEngine();
            var openRes = engine.ExecuteTool(OwnerBrain, tempDir, "open_file", JsonSerializer.Serialize(new { path = docPath }));
            Assert.False(openRes.IsError, openRes.Text);

            // 1. frame.clone
            var cloneRes = engine.ExecuteTool(OwnerBrain, tempDir, "run_command", JsonSerializer.Serialize(new
            {
                command = "frame.clone",
                path = docPath,
                @params = new { nodeId = 2, name = "Settings Variant B", offsetX = 64.0, offsetY = 12.0 },
            }));
            Assert.False(cloneRes.IsError, cloneRes.Text);
            using var cloneDoc = JsonDocument.Parse(cloneRes.Text);
            var clonedId = cloneDoc.RootElement.GetProperty("nodeId").GetInt32();
            Assert.True(clonedId > 4);

            var readClone = engine.ExecuteTool(OwnerBrain, tempDir, "read_node", JsonSerializer.Serialize(new { nodeId = clonedId, path = docPath }));
            Assert.False(readClone.IsError, readClone.Text);
            using var readCloneDoc = JsonDocument.Parse(readClone.Text);
            var clonedNode = readCloneDoc.RootElement.GetProperty("node");
            Assert.Equal("Settings Variant B", clonedNode.GetProperty("name").GetString());
            Assert.Equal(64.0, clonedNode.GetProperty("x").GetDouble());
            Assert.Equal(1, readCloneDoc.RootElement.GetProperty("resolvedChildren").GetArrayLength());

            // 2. layout.set
            var layoutRes = engine.ExecuteTool(OwnerBrain, tempDir, "run_command", JsonSerializer.Serialize(new
            {
                command = "layout.set",
                path = docPath,
                @params = new { nodeId = clonedId, direction = "vertical", gap = 16.0, padding = 24.0, mainAlign = "center", crossAlign = "min", wrap = true },
            }));
            Assert.False(layoutRes.IsError, layoutRes.Text);

            var afterLayout = engine.ExecuteTool(OwnerBrain, tempDir, "read_node", JsonSerializer.Serialize(new { nodeId = clonedId, path = docPath }));
            using var afterLayoutDoc = JsonDocument.Parse(afterLayout.Text);
            var ln = afterLayoutDoc.RootElement.GetProperty("node");
            Assert.Equal("VERTICAL", ln.GetProperty("layoutMode").GetString());
            Assert.Equal(16.0, ln.GetProperty("itemSpacing").GetDouble());
            Assert.Equal(24.0, ln.GetProperty("paddingTop").GetDouble());
            Assert.Equal("WRAP", ln.GetProperty("layoutWrap").GetString());

            // 3. style.set
            var styleRes = engine.ExecuteTool(OwnerBrain, tempDir, "run_command", JsonSerializer.Serialize(new
            {
                command = "style.set",
                path = docPath,
                @params = new
                {
                    nodeId = clonedId,
                    fill = "#112233",
                    fillToken = "surface.elevated",
                    stroke = "#334455",
                    strokeWeight = 1.5,
                    cornerRadius = 12.0,
                    opacity = 0.95,
                    fontFamily = "Inter",
                    fontSize = 14.0,
                },
            }));
            Assert.False(styleRes.IsError, styleRes.Text);

            var afterStyle = engine.ExecuteTool(OwnerBrain, tempDir, "read_node", JsonSerializer.Serialize(new { nodeId = clonedId, path = docPath }));
            using var afterStyleDoc = JsonDocument.Parse(afterStyle.Text);
            var sn = afterStyleDoc.RootElement.GetProperty("node");
            Assert.Equal(12.0, sn.GetProperty("cornerRadius").GetDouble());
            Assert.Equal("surface.elevated", sn.GetProperty("fillStyleId").GetString());
            Assert.Equal("surface.elevated", sn.GetProperty("boundVariables").GetProperty("fills").GetString());
            Assert.Equal("Inter", sn.GetProperty("fontFamily").GetString());

            // 4. component.instantiate
            var instRes = engine.ExecuteTool(OwnerBrain, tempDir, "run_command", JsonSerializer.Serialize(new
            {
                command = "component.instantiate",
                path = docPath,
                @params = new
                {
                    componentName = "StatusChip",
                    parentId = clonedId,
                    name = "OnlineChip",
                    overrides = new { label = "Connected" },
                },
            }));
            Assert.False(instRes.IsError, instRes.Text);
            using var instDoc = JsonDocument.Parse(instRes.Text);
            var instId = instDoc.RootElement.GetProperty("nodeId").GetInt32();

            var readInst = engine.ExecuteTool(OwnerBrain, tempDir, "read_node", JsonSerializer.Serialize(new { nodeId = instId, path = docPath }));
            using var readInstDoc = JsonDocument.Parse(readInst.Text);
            var inNode = readInstDoc.RootElement.GetProperty("node");
            Assert.Equal("instance", inNode.GetProperty("type").GetString());
            Assert.Equal(4, inNode.GetProperty("componentId").GetInt32());
            Assert.Equal("Connected", inNode.GetProperty("overrides").GetProperty("label").GetString());
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task DevContainerTools_EnforcesLeaseTokenCustody_And_AuthGate()
    {
        await using var os = TestOS.Local(o => o.DefaultBrain = OwnerBrain);
        const string secretLeaseToken = "lease-secret-do-not-leak-999";
        var transport = new FakeOrchestratorTransport(secretLeaseToken);
        using var client = new DevContainerSlotPoolClient(transport: transport);

        var (ownerCaller, ownerHttp) = CreateMcpCaller(os, isGuest: false);
        var tools = new DevContainerTools(ownerCaller, NullLogger<DevContainerTools>.Instance, client, client, ownerHttp);

        // Status
        var statusRes = await tools.Status(cancellationToken: Ct);
        Assert.False(statusRes.IsError ?? false, GetText(statusRes));
        Assert.DoesNotContain(secretLeaseToken, GetText(statusRes), StringComparison.Ordinal);

        // Acquire (never leaks lease_token)
        var acquireRes = await tools.Acquire("intochat", allowHosts: ["api.github.com"], cancellationToken: Ct);
        Assert.False(acquireRes.IsError ?? false, GetText(acquireRes));
        var acquireText = GetText(acquireRes);
        Assert.Contains("slot-42", acquireText, StringComparison.Ordinal);
        Assert.DoesNotContain(secretLeaseToken, acquireText, StringComparison.Ordinal);
        Assert.DoesNotContain("lease_token", acquireText, StringComparison.OrdinalIgnoreCase);

        // Exec (uses server-side lease token and redacts any echo)
        var execRes = await tools.Exec("slot-42", ["dotnet", "build"], cancellationToken: Ct);
        Assert.False(execRes.IsError ?? false, GetText(execRes));
        var execText = GetText(execRes);
        Assert.DoesNotContain(secretLeaseToken, execText, StringComparison.Ordinal);
        Assert.Contains("REDACTED", execText, StringComparison.OrdinalIgnoreCase);

        // Fs
        var fsRes = await tools.Fs("read", "slot-42", path: "README.md", cancellationToken: Ct);
        Assert.False(fsRes.IsError ?? false, GetText(fsRes));
        Assert.Contains("hello from slot", GetText(fsRes), StringComparison.Ordinal);

        // Park & Resume & Release
        var parkRes = await tools.Park("slot-42", cancellationToken: Ct);
        Assert.False(parkRes.IsError ?? false, GetText(parkRes));
        var resumeRes = await tools.Resume("slot-42", cancellationToken: Ct);
        Assert.False(resumeRes.IsError ?? false, GetText(resumeRes));
        Assert.DoesNotContain(secretLeaseToken, GetText(resumeRes), StringComparison.Ordinal);
        var releaseRes = await tools.Release("slot-42", cancellationToken: Ct);
        Assert.False(releaseRes.IsError ?? false, GetText(releaseRes));

        // Guest rejection
        var (guestCaller, guestHttp) = CreateMcpCaller(os, isGuest: true);
        var guestTools = new DevContainerTools(guestCaller, NullLogger<DevContainerTools>.Instance, client, client, guestHttp);
        var denied = await guestTools.Status(cancellationToken: Ct);
        Assert.True(denied.IsError ?? false);
        Assert.Contains("UnauthorizedAccessException", GetText(denied), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CiRunnerTools_Supports_Status_Logs_Dispatch_And_AuthGate()
    {
        await using var os = TestOS.Local(o => o.DefaultBrain = OwnerBrain);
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
        await using var os = TestOS.Local(o => o.DefaultBrain = OwnerBrain);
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

    private static (McpCaller Caller, IHttpContextAccessor Http) CreateMcpCaller(TestOS os, bool isGuest)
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
            EdgeSession.Set(ctx, new EdgeSession(os.Edge.Person("owner", "owner", OwnerBrain), CallerProofKinds.Presence));
        }

        var accessor = new HttpContextAccessor { HttpContext = ctx };
        var caller = new McpCaller(accessor, Options.Create(auth), os, os.Edge);
        return (caller, accessor);
    }

    private static void CreateSampleFigCraftArchive(string path)
    {
        var doc = new JsonObject
        {
            ["name"] = "Test Kit",
            ["format"] = "figcraft",
            ["version"] = 1,
            ["next_id"] = 5,
            ["pages"] = new JsonArray(1),
            ["nodes"] = new JsonObject
            {
                ["1"] = new JsonObject { ["id"] = 1, ["type"] = "page", ["name"] = "Page 1", ["children"] = new JsonArray(2, 4) },
                ["2"] = new JsonObject { ["id"] = 2, ["type"] = "frame", ["name"] = "Settings", ["parent"] = 1, ["x"] = 0.0, ["y"] = 0.0, ["width"] = 600.0, ["height"] = 400.0, ["children"] = new JsonArray(3) },
                ["3"] = new JsonObject { ["id"] = 3, ["type"] = "text", ["name"] = "Title", ["parent"] = 2, ["characters"] = "Settings" },
                ["4"] = new JsonObject { ["id"] = 4, ["type"] = "component", ["name"] = "StatusChip", ["parent"] = 1, ["width"] = 120.0, ["height"] = 28.0, ["children"] = new JsonArray() },
            },
        };

        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        var entry = zip.CreateEntry("document.json");
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(doc.ToJsonString());
    }

    private sealed class FakeOrchestratorTransport(string leaseToken) : IDevContainerOrchestratorTransport
    {
        public Task<OrchestratorIpcEnvelopeResponse> CallAsync(string method, JsonElement? payload, CancellationToken ct)
        {
            object? responsePayload = method switch
            {
                "operator_pool" => new OrchestratorPoolStatus(
                    Version: "v1",
                    Paused: false,
                    PoolCpuLimit: 8,
                    Ram: new OrchestratorRamTelemetry(16_000_000_000, 2_000_000_000, 14_000_000_000, 3_000_000_000),
                    ExecQueueDepth: 0,
                    Slots: []),
                "acquire" => new OrchestratorAcquireResponse(
                    SlotId: "slot-42",
                    LeaseToken: leaseToken,
                    ProjectKey: "intochat",
                    ProjectLabel: "intochat",
                    Holder: "owner:mcp",
                    State: "active",
                    Ephemeral: false,
                    Reused: false,
                    AllowedHosts: ["api.github.com"],
                    WorkspacePaths: new Dictionary<string, string> { ["default"] = "/workspaces/intochat" }),
                "exec" => new OrchestratorExecResponse(
                    SlotId: "slot-42",
                    ExitCode: 0,
                    Stdout: $"Build succeeded (token={leaseToken})",
                    Stderr: string.Empty,
                    DurationMs: 120),
                "fs" => new OrchestratorSlotFsResponse(
                    Target: "slot-42",
                    Path: "README.md",
                    Content: "hello from slot",
                    SizeBytes: 15),
                "park" => new OrchestratorParkResponse("slot-42", "parked"),
                "resume" => new OrchestratorResumeResponse(
                    SlotId: "slot-42",
                    LeaseToken: leaseToken,
                    ProjectKey: "intochat",
                    ProjectLabel: "intochat",
                    Holder: "owner:mcp",
                    State: "active",
                    Ephemeral: false,
                    Reused: true),
                "release" => new OrchestratorReleaseResponse("slot-42", "released", true),
                _ => throw new InvalidOperationException($"Unexpected method {method}"),
            };

            var elem = JsonSerializer.SerializeToElement(responsePayload, responsePayload.GetType());
            return Task.FromResult(new OrchestratorIpcEnvelopeResponse(true, "req-1", null, elem));
        }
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
