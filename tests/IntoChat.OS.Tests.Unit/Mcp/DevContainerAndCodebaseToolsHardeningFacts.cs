using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using IntoChat.OS.Boot.Contracts;
using IntoChat.OS.Kernel.Mcp;
using IntoChat.OS.Kernel.Mcp.Tools;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Session;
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

public sealed class DevContainerAndCodebaseToolsHardeningFacts
{
    private static readonly BrainId OwnerBrain = new("owner");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task DevContainerTools_Status_Scopes_Slots_And_Counts_To_Caller_Brain()
    {
        await using var os = TestOS.Local(o => o.DefaultBrain = OwnerBrain);
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        var pool = new FakeCompartmentSlotPool(
            new CompartmentPoolSnapshot(
                Connected: true,
                Paused: false,
                PoolRamLimitBytes: 16_000_000_000,
                LiveRamUsedBytes: 4_000_000_000,
                PoolCpuLimitCores: 8.0,
                ActiveSlots: 3,
                ParkedSlots: 2,
                QueuedExecCount: 0,
                Slots:
                [
                    new CompartmentSlotLease("slot-owner-1", "proj-a", "brain/owner/mcp", CompartmentSlotState.Active, "/ws/1"),
                    new CompartmentSlotLease("slot-owner-2", "proj-a", "brain/owner/worker-1", CompartmentSlotState.Parked, "/ws/2"),
                    new CompartmentSlotLease("slot-other-1", "proj-b", "brain/other-brain/mcp", CompartmentSlotState.Active, "/ws/3"),
                    new CompartmentSlotLease("slot-other-2", "proj-b", "brain/other-brain/mcp", CompartmentSlotState.Active, "/ws/4"),
                    new CompartmentSlotLease("slot-other-3", "proj-b", "brain/owner2/mcp", CompartmentSlotState.Parked, "/ws/5"),
                ]));
        var ops = new FakeOrchestratorSlotOperations();

        var (ownerCaller, ownerHttp) = CreateMcpCaller(os, isGuest: false);
        var tools = new DevContainerTools(ownerCaller, NullLogger<DevContainerTools>.Instance, pool, ops, ownerHttp);

        var res = await tools.Status(cancellationToken: Ct);
        Assert.False(res.IsError ?? false, GetText(res));

        using var doc = JsonDocument.Parse(GetText(res));
        var root = doc.RootElement;
        Assert.Equal(1, root.GetProperty("activeSlots").GetInt32());
        Assert.Equal(1, root.GetProperty("parkedSlots").GetInt32());

        var slotIds = root.GetProperty("slots")
            .EnumerateArray()
            .Select(static s => s.GetProperty("slotId").GetString())
            .ToArray();
        Assert.Equal(["slot-owner-1", "slot-owner-2"], slotIds);
    }

    [Fact]
    public async Task DevContainerTools_Fs_Allowlists_Op_Before_Main_Guard()
    {
        await using var os = TestOS.Local(o => o.DefaultBrain = OwnerBrain);
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        var pool = new FakeCompartmentSlotPool(EmptySnapshot());
        var ops = new FakeOrchestratorSlotOperations();

        var (ownerCaller, ownerHttp) = CreateMcpCaller(os, isGuest: false);
        var tools = new DevContainerTools(ownerCaller, NullLogger<DevContainerTools>.Instance, pool, ops, ownerHttp);

        // Disallowed op against @main must fail with ArgumentException before the @main guard
        var res = await tools.Fs("delete", "@main", path: "README.md", cancellationToken: Ct);
        Assert.True(res.IsError ?? false);
        Assert.Contains("ArgumentException", GetText(res), StringComparison.Ordinal);
        Assert.Equal(0, ops.CallCount);

        // Write against @main still fails with UnauthorizedAccessException
        var writeMain = await tools.Fs("write", "@main", path: "README.md", content: "x", cancellationToken: Ct);
        Assert.True(writeMain.IsError ?? false);
        Assert.Contains("UnauthorizedAccessException", GetText(writeMain), StringComparison.Ordinal);
        Assert.Equal(0, ops.CallCount);

        // Allowed read against @main succeeds
        var readMain = await tools.Fs("READ", "@main", path: "README.md", cancellationToken: Ct);
        Assert.False(readMain.IsError ?? false, GetText(readMain));
        Assert.Equal(1, ops.CallCount);
        Assert.Equal("read", ops.LastRequest?.Op);
    }

    [Fact]
    public async Task DevContainerTools_Fs_Requires_Exact_ScopedHolder_Match()
    {
        await using var os = TestOS.Local(o => o.DefaultBrain = OwnerBrain);
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        var pool = new FakeCompartmentSlotPool(
            new CompartmentPoolSnapshot(
                Connected: true,
                Paused: false,
                PoolRamLimitBytes: 16_000_000_000,
                LiveRamUsedBytes: 1_000_000_000,
                PoolCpuLimitCores: 4.0,
                ActiveSlots: 1,
                ParkedSlots: 0,
                QueuedExecCount: 0,
                Slots:
                [
                    new CompartmentSlotLease("slot-1", "proj-a", "brain/owner/worker-a", CompartmentSlotState.Active, "/ws/1"),
                ]));
        var ops = new FakeOrchestratorSlotOperations();

        var (ownerCaller, ownerHttp) = CreateMcpCaller(os, isGuest: false);
        var tools = new DevContainerTools(ownerCaller, NullLogger<DevContainerTools>.Instance, pool, ops, ownerHttp);

        // Different holder suffix under the same brain must be rejected (no brainPrefix fallback)
        var denied = await tools.Fs("read", "slot-1", path: "README.md", holder: "worker-b", cancellationToken: Ct);
        Assert.True(denied.IsError ?? false);
        Assert.Contains("UnauthorizedAccessException", GetText(denied), StringComparison.Ordinal);
        Assert.Equal(0, ops.CallCount);

        // Default holder ("mcp") also does not match "worker-a"
        var deniedDefault = await tools.Fs("read", "slot-1", path: "README.md", cancellationToken: Ct);
        Assert.True(deniedDefault.IsError ?? false);
        Assert.Contains("UnauthorizedAccessException", GetText(deniedDefault), StringComparison.Ordinal);
        Assert.Equal(0, ops.CallCount);

        // Exact matching holder succeeds
        var allowed = await tools.Fs("read", "slot-1", path: "README.md", holder: "worker-a", cancellationToken: Ct);
        Assert.False(allowed.IsError ?? false, GetText(allowed));
        Assert.Equal(1, ops.CallCount);
    }

    [Fact]
    public async Task CodebaseTools_View_Preserves_TreeNodes_When_Query_Is_Null()
    {
        await using var os = TestOS.Local(o => o.DefaultBrain = OwnerBrain);
        os.Register<FakeCodebaseSessionNeuron>();
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        var (ownerCaller, ownerHttp) = CreateMcpCaller(os, isGuest: false);
        var tools = new CodebaseTools(os.Proxies, ownerCaller, NullLogger<CodebaseTools>.Instance, ownerHttp);

        var viewNull = await tools.View(query: null, cancellationToken: Ct);
        Assert.False(viewNull.IsError ?? false, GetText(viewNull));
        using (var doc = JsonDocument.Parse(GetText(viewNull)))
        {
            var nodes = doc.RootElement.GetProperty("treeNodes")
                .EnumerateArray()
                .Select(static e => e.GetString())
                .ToArray();
            Assert.Equal(["src/App.cs", "src/Kernel.cs"], nodes);
        }

        var viewQuery = await tools.View(query: "App", cancellationToken: Ct);
        Assert.False(viewQuery.IsError ?? false, GetText(viewQuery));
        using (var doc = JsonDocument.Parse(GetText(viewQuery)))
        {
            var nodes = doc.RootElement.GetProperty("treeNodes")
                .EnumerateArray()
                .Select(static e => e.GetString())
                .ToArray();
            Assert.Equal(["class:App@src/App.cs:10"], nodes);
        }
    }

    [Fact]
    public async Task CodebaseTools_Open_And_VerifyBuildOracle_Are_Gated_By_LocalBrainToolAuth()
    {
        await using var os = TestOS.Local(o => o.DefaultBrain = OwnerBrain);
        os.Register<FakeCodebaseSessionNeuron>();
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        // Owner with local presence succeeds
        var (ownerCaller, ownerHttp) = CreateMcpCaller(os, isGuest: false);
        var ownerTools = new CodebaseTools(os.Proxies, ownerCaller, NullLogger<CodebaseTools>.Instance, ownerHttp);

        var openOk = await ownerTools.Open("intochat", cancellationToken: Ct);
        Assert.False(openOk.IsError ?? false, GetText(openOk));

        var verifyOk = await ownerTools.VerifyBuildOracle(cancellationToken: Ct);
        Assert.False(verifyOk.IsError ?? false, GetText(verifyOk));

        // Guest / non-local-owner is rejected by LocalBrainToolAuth.AuthorizeBrain
        var (guestCaller, guestHttp) = CreateMcpCaller(os, isGuest: true);
        var guestTools = new CodebaseTools(os.Proxies, guestCaller, NullLogger<CodebaseTools>.Instance, guestHttp);

        var openDenied = await guestTools.Open("intochat", cancellationToken: Ct);
        Assert.True(openDenied.IsError ?? false);
        Assert.Contains("UnauthorizedAccessException", GetText(openDenied), StringComparison.Ordinal);

        var verifyDenied = await guestTools.VerifyBuildOracle(cancellationToken: Ct);
        Assert.True(verifyDenied.IsError ?? false);
        Assert.Contains("UnauthorizedAccessException", GetText(verifyDenied), StringComparison.Ordinal);
    }

    private static CompartmentPoolSnapshot EmptySnapshot()
        => new(true, false, 16_000_000_000, 0, 4.0, 0, 0, 0, []);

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

    private sealed class FakeCompartmentSlotPool(CompartmentPoolSnapshot snapshot) : ICompartmentSlotPool
    {
        public Task<CompartmentSlotLease> AcquireAsync(
            string holder,
            string projectSlugOrPath,
            string? branchName = null,
            IReadOnlyList<string>? extraAllowedHosts = null,
            CancellationToken ct = default)
            => throw new NotImplementedException();

        public Task<CompartmentExecResult> ExecAsync(
            string holder,
            string slotId,
            IReadOnlyList<string> command,
            string? workingDirectory = null,
            CancellationToken ct = default)
            => throw new NotImplementedException();

        public Task<string> ReadReadOnlyMainFileAsync(
            string projectSlugOrPath,
            string relativePath,
            int? startLine = null,
            int? endLine = null,
            CancellationToken ct = default)
            => throw new NotImplementedException();

        public Task<CompartmentSlotLease> ParkAsync(string holder, string slotId, CancellationToken ct = default)
            => throw new NotImplementedException();

        public Task<CompartmentSlotLease> ResumeAsync(string holder, string slotId, CancellationToken ct = default)
            => throw new NotImplementedException();

        public Task ReleaseAsync(string holder, string slotId, CancellationToken ct = default)
            => throw new NotImplementedException();

        public Task<CompartmentPoolSnapshot> GetPoolSnapshotAsync(string? projectFilter = null, CancellationToken ct = default)
            => Task.FromResult(snapshot);
    }

    private sealed class FakeOrchestratorSlotOperations : IOrchestratorSlotOperations
    {
        public int CallCount { get; private set; }
        public OrchestratorSlotFsRequest? LastRequest { get; private set; }

        public Task<OrchestratorSlotFsResponse> SlotFsAsync(OrchestratorSlotFsRequest request, CancellationToken ct = default)
        {
            CallCount++;
            LastRequest = request;
            return Task.FromResult(new OrchestratorSlotFsResponse(
                Target: request.Target,
                Path: request.Path,
                Content: "ok",
                Sha256: null,
                Matches: null,
                Diff: null,
                SizeBytes: 2,
                Truncated: false));
        }

        public Task<OrchestratorAuthUnlockResponse> AuthUnlockAsync(string? key, string? project, string kind, string token, CancellationToken ct)
            => throw new NotImplementedException();
    }

    [Neuron("codebase.session")]
    private sealed class FakeCodebaseSessionNeuron : Neuron, ICodebaseSession
    {
        private static readonly CodebaseSessionInfo SampleInfo = new(
            Repository: "/repo/intochat",
            WorktreePath: "/repo/intochat",
            SolutionPath: "IntoChat.OS.slnx",
            Selection: CodebaseSelection.None,
            ExpandedPaths: [],
            TreeNodes: ["src/App.cs", "src/Kernel.cs"],
            RoslynSnapshot: null,
            CodeGraphSnapshot: null,
            Tasks: [],
            Revision: 1,
            LastAction: null);

        public Task<CodebaseSessionInfo> Open(string repository, string? solutionPath = null, CancellationToken cancellationToken = default)
            => Task.FromResult(SampleInfo);

        public Task<CodebaseSessionInfo> State(CancellationToken cancellationToken = default)
            => Task.FromResult(SampleInfo);

        public Task<CodebaseSelection> Select(
            string kind,
            string? path = null,
            int? line = null,
            int? column = null,
            string? symbolId = null,
            string? symbol = null,
            string? detail = null,
            CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<CodebaseSessionInfo> Expand(string path, bool isExpanded, CancellationToken cancellationToken = default)
            => Task.FromResult(SampleInfo);

        public Task<CodebaseSymbolHit[]> Search(string query, int limit = 25, CancellationToken cancellationToken = default)
            => Task.FromResult<CodebaseSymbolHit[]>([new CodebaseSymbolHit("App", "class", "src/App.cs", 10, null)]);

        public Task<CodebaseTaskItem[]> RefreshTasks(CancellationToken cancellationToken = default)
            => Task.FromResult<CodebaseTaskItem[]>([]);

        public Task<CodebaseFileLine[]> ReadLines(int? aroundLine = null, int radius = 20, CancellationToken cancellationToken = default)
            => Task.FromResult<CodebaseFileLine[]>([]);

        public Task<CodebaseTaskItem> CancelTask(string workId, string? reason = null, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<CodebaseTaskItem> CompleteTask(string workId, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<CodebaseTrashResult> RequestTrash(string? path = null, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<DecisionOutcomeResult> RecordTurnOutcome(
            string domain,
            string contextText,
            string action,
            double outcomeScore,
            string? turnId = null,
            CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<CodebaseBuildOracleReport> VerifyBuildOracle(
            string? targetProjectOrSolution = null,
            string? turnId = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new CodebaseBuildOracleReport(
                Succeeded: true,
                ExitCode: 0,
                DiagnosticCodes: [],
                DiffSummary: "clean",
                OutputExcerpt: "Build succeeded",
                RecordedOutcome: null));

        public Task<CodebaseAtlasSnapshot> BuildAtlas(string? focusPath = null, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
    }
}
