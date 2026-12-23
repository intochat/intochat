using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using DigitalBrain;
using IntoChat.Capabilities.Identity;
using IntoChat.Neurons;
using IntoChat.Testing;
using IntoChat.Boot.Contracts;
using IntoChat.Kernel.Mcp;
using IntoChat.Kernel.Mcp.Tools;
using IntoChat.Modules.AI.Decisions;
using IntoChat.Modules.Apps.Session;
using IntoChat.Modules.Identity.Accounts;
using IntoChat.Modules.Identity.Edge;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;

namespace IntoChat.Tests.Unit.Mcp;

public sealed class DevContainerAndCodebaseToolsHardeningFacts
{
    private static readonly BrainId OwnerBrain = new("owner");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CodebaseTools_View_Preserves_TreeNodes_When_Query_Is_Null()
    {
        await using var os = TestHost.Local(o => o.DefaultBrain = OwnerBrain);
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
        await using var os = TestHost.Local(o => o.DefaultBrain = OwnerBrain);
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

    [Neuron("codebase.session")]
    private sealed class FakeCodebaseSessionNeuron : Neuron, ICodebaseSession
    {
        private static readonly CodebaseSessionInfo SampleInfo = new(
            Repository: "/repo/intochat",
            WorktreePath: "/repo/intochat",
            SolutionPath: "IntoChat.slnx",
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