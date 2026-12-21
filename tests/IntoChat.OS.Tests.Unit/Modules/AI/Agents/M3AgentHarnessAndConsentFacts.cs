using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Capabilities.Storage.Confinement;
using DigitalBrain.Capabilities.Storage.Gating;
using DigitalBrain.Confirmation;
using DigitalBrain.Testing;
using DigitalBrain.Testing.Conformance.Storage;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.Modules.Devices.Runtimes.Ollama;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Infrastructure.HostEdge;
using IntoChat.OS.Modules.Infrastructure.Workspace;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OllamaSharp.Models;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Agents;

public sealed class M3AgentHarnessAndConsentFacts : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _tempDir = PathConfinement.Normalize(Directory.CreateTempSubdirectory("m3-harness-").FullName);

    [Fact]
    public async Task ConfirmationPlan_AskFolderRootConsent_ClassifiesAsApprovalKindGrant()
    {
        await using var os = TestOS.Local().Register<ApprovalsNeuron>();
        var owner = TestCallers.Stand(os.Edge.Person("alice", "alice", new BrainId("owner")), Standing.Owner);
        var plan = RootConsentElevation.BuildApprovalCard("grant-root-1", _tempDir, "fs_read");
        Assert.Equal(ConfirmationPlan.FolderRootGrantKind, plan.Kind);
        Assert.Equal(3, plan.Options.Length);

        using (os.Edge.Enter(owner))
        {
            _ = os.Get<IConfirmationRequests>(IConfirmationRequests.Of(new BrainId("owner"))).Request(plan);
            await AsyncWait.EventuallyAsync(() => os.Confirmations.Waiting.Count == 1, ct: Ct);
            using var kernelScope = os.Edge.EnterKernel(new BrainId("owner"));
            var approvals = await os.Get<IApprovals>(IApprovals.Key("owner")).Pending(Ct);
            var item = Assert.Single(approvals);
            Assert.Equal(ApprovalKind.Grant, item.Kind);
            Assert.Equal(_tempDir, item.Subject);
        }
    }

    [Fact]
    public void RootConsentElevation_BlocksHardDeniedSystemAndSecretPaths()
    {
        var secretPath = Path.Combine(_tempDir, ".ssh", "id_rsa");
        Assert.True(RootConsentElevation.IsHardDeniedPath(secretPath));
        Assert.False(RootConsentElevation.IsHardDeniedPath(Path.Combine(_tempDir, "app.exe")));
        if (OperatingSystem.IsWindows())
        {
            Assert.True(RootConsentElevation.IsHardDeniedPath(@"C:\Windows\System32\cmd.exe"));
        }
    }

    [Fact]
    public async Task RootConsentElevation_PausesOnConfinementDeniedGrantsSessionLeaseAndResumes()
    {
        var targetFile = Path.Combine(_tempDir, "sample.txt");
        await File.WriteAllTextAsync(targetFile, "hello-m3", Ct);
        await using var os = TestOS.Local();
        var leaseStore = new SessionRootLeaseStore(os.Edge);
        var probe = new CountingProbe();
        var services = new ServiceCollection()
            .AddSingleton<ISessionRootLease>(leaseStore)
            .AddSingleton<IToolEnvironmentProbe>(probe)
            .AddSingleton<IConfirmations>(new TestOsConfirmations(os, new BrainId("owner")))
            .BuildServiceProvider();

        var fn = AIFunctionFactory.Create(async (string path) =>
        {
            var roots = leaseStore.GetActiveRoots("owner", "conv-1");
            var resolved = PathConfinement.Resolve(roots, path);
            return await File.ReadAllTextAsync(resolved, Ct);
        }, "fs_read");

        var callTask = InvokeWithElevationAsync(fn, targetFile, services, os.Edge);
        await AsyncWait.EventuallyAsync(() => os.Confirmations.Waiting.Count == 1, ct: Ct);
        await os.Confirmations.ChooseOption(os.Confirmations.Waiting[0].PlanId, 1);

        var result = await callTask;
        Assert.Equal("hello-m3", result?.ToString());
        Assert.True(leaseStore.HasActiveLease("owner", "conv-1", _tempDir, writeAccess: true));
        Assert.Equal(1, probe.Invalidations);
    }

    [Fact]
    public async Task StorageWriteGate_HonorsTierTwoSessionTrustForNonDestructiveWritesOnly()
    {
        var storage = new InMemoryStorage();
        var root = Assert.Single(await storage.Roots(Ct));
        var edge = TestEdge.Authority;
        var caller = edge.Agent(new Actor.Person("p", "a"), new BrainId("b1"), "conv-trust");
        var neuronId = new NeuronId(new BrainId("b1"), "windows", "w1");
        ToolApproval.GrantSessionTrust("conv-trust");
        try
        {
            var writePlan = WritePlan.WriteFile(root.Id, "note.txt", System.Text.Encoding.UTF8.GetBytes("ok"), ConflictPolicy.Fail);
            await StorageWriteGate.AuthorizeAsync(neuronId, storage, writePlan, caller, null, null, ToolApproval.SessionWriteTrustHook, StorageWritePolicy.AlwaysConfirm, Ct);

            var deletePlan = WritePlan.Delete(root.Id, permanent: true);
            await Assert.ThrowsAsync<Denied>(() => StorageWriteGate.AuthorizeAsync(
                neuronId, storage, deletePlan, caller, null, null, ToolApproval.SessionWriteTrustHook, StorageWritePolicy.AlwaysConfirm, Ct));
        }
        finally
        {
            ToolApproval.RevokeSessionTrust("conv-trust");
        }
    }

    [Fact]
    public void ToolApproval_AndCoreToolSets_ClassifyReadOnlyVsTierTwoAndFsTools()
    {
        Assert.True(ToolApproval.IsReadOnlyShellCommand("git status"));
        Assert.True(ToolApproval.IsReadOnlyShellCommand("Airesoft.DisAsm --info"));
        Assert.False(ToolApproval.IsReadOnlyShellCommand("dotnet build"));

        var fsWrite = AIFunctionFactory.Create(() => "ok", "fs_write");
        var fsRead = AIFunctionFactory.Create(() => "ok", "fs_read");
        Assert.True(ToolApproval.RequiresTierTwoApproval(fsWrite, null, "conv-untrusted"));
        Assert.False(ToolApproval.RequiresTierTwoApproval(fsRead, null, "conv-untrusted"));

        Assert.True(ToolCatalogScoring.IsCoreTool(AIFunctionFactory.Create(() => "ok", "fs_read")));
        Assert.True(ToolCatalogScoring.IsCoreTool(AIFunctionFactory.Create(() => "ok", "os_shell_run")));
        Assert.True(ToolCatalogScoring.IsCoreTool(AIFunctionFactory.Create(() => "ok", "os_shell_which")));
        Assert.True(ToolCatalogScoring.IsCoreTool(AIFunctionFactory.Create(() => "ok", "files_find")));
        Assert.True(ToolCatalogScoring.IsCoreTool(AIFunctionFactory.Create(() => "ok", "files_read")));
        Assert.False(ToolCatalogScoring.IsCoreTool(AIFunctionFactory.Create(() => "ok", "alpha_filler_00")));
    }

    [Fact]
    public async Task LocalEngineeringToolsAndEnvironmentBlock_AreUnblockedForLocalProviders()
    {
        var tools = new List<AIFunction>
        {
            AIFunctionFactory.Create(() => "ok", "fs_read"),
            AIFunctionFactory.Create(() => "ok", "fs_glob"),
            AIFunctionFactory.Create(() => "ok", "os_shell_run"),
            AIFunctionFactory.Create(() => "ok", "os_shell_which"),
        };
        var surface = new ActiveToolSurface(tools, [.. tools], [], [], null, [], [], null, []);
        var plan = new TurnPlan("owner", "owner/conv/1", "r-1", [], null, new AiMessage("user", [new AiText("Inspect mycliagent.exe")]), "help", [], null, null, 8, false);
        var resolved = new ResolvedModel(AiProvider.Ollama, "huihui_ai/qwen3-abliterated:14b", null, null, "r1", Abilities.Text | Abilities.Tools, null, null);
        await AgentTurnToolInvoker.FinalizeActiveToolsAsync(surface, plan, resolved, null, NullLogger.Instance, Ct);

        var env = new ToolEnvironmentSnapshot("Windows 11", "X64", "pwsh", [_tempDir], [new DetectedCliTool("Airesoft.DisAsm", @"C:\tools\Airesoft.DisAsm.exe")], DateTimeOffset.UtcNow);
        var catalog = new ModelCatalog(new ServiceCollection().BuildServiceProvider(), new StaticOptionsMonitor<AIOptions>(new AIOptions()));
        var (opts, _, _) = AgentTurnOptionsBuilder.BuildTurnOptions(catalog, plan, null, null, resolved, surface.ActiveTools, [], env);

        Assert.Contains("fs_read", surface.ActiveTools.OfType<AIFunction>().Select(static f => f.Name));
        Assert.Contains("<environment>", opts.Instructions, StringComparison.Ordinal);
        Assert.Contains("Airesoft.DisAsm", opts.Instructions, StringComparison.Ordinal);
    }

    [Fact]
    public void OllamaCards_InfersToolsForCustomQwenTagAndExcludesEmbeddingModels()
    {
        var customCard = OllamaCards.FromTag(new Model { Name = "huihui_ai/qwen3-abliterated:14b", Size = 9_000_000_000 }, new ShowModelResponse { Details = new Details { Family = "qwen3", ParameterSize = "14B" }, Capabilities = ["completion"] });
        Assert.True(customCard.Can.HasFlag(Abilities.Tools));

        var embedCard = OllamaCards.FromTag(new Model { Name = "nomic-embed-text:latest", Size = 300_000_000 }, new ShowModelResponse { Details = new Details { Family = "nomic-bert" }, Capabilities = ["embedding"] });
        Assert.False(embedCard.Can.HasFlag(Abilities.Tools));
    }

    private static async Task<object?> InvokeWithElevationAsync(AIFunction fn, string targetFile, ServiceProvider services, EdgeAuthority edge)
    {
        var plan = new TurnPlan("owner", "conv-1", "r-1", [], null, new AiMessage("user", [new AiText("read file")]), "help", [], null, null, 8, false);
        var resolved = new ResolvedModel(AiProvider.OpenAI, "gpt-5", null, null, "r1", Abilities.Text | Abilities.Tools, null, null);
        var desc = new ModelDescriptor("OpenAI", "gpt-5", null, "r1", CapabilitySupport.Supported, CapabilitySupport.Supported, CapabilitySupport.Supported);
        var surface = new ActiveToolSurface([fn], [fn], [], [fn], null, [], [], null, []);
        var ctx = new FunctionInvocationContext { Function = fn, CallContent = new FunctionCallContent("c-1", "fs_read", new Dictionary<string, object?> { ["path"] = targetFile }), Arguments = new AIFunctionArguments { ["path"] = targetFile } };
        return await AgentTurnToolInvoker.InvokeToolAsync(ctx, plan, resolved, desc, new ChatOptions(), [], surface, [fn], edge, false, () => TurnCompactionFactory.CalculateBudget(resolved, desc, null, [fn], []), _ => { }, (_, _) => Task.CompletedTask, _ => { }, NullLogger.Instance, Ct, services);
    }

    public void Dispose() => TempDirectory.DeleteIfPresent(_tempDir);

    private sealed class CountingProbe : IToolEnvironmentProbe
    {
        public int Invalidations { get; private set; }
        public Task<ToolEnvironmentSnapshot> ProbeAsync(string brainId, CancellationToken cancellationToken = default)
            => Task.FromResult(new ToolEnvironmentSnapshot("Windows", "X64", "pwsh", [], [], DateTimeOffset.UtcNow));
        public void InvalidateCache(string? brainId = null) => Invalidations++;
    }

    private sealed class TestOsConfirmations(TestOS os, BrainId brain) : IConfirmations
    {
        public ConfirmationPolicy Policy => os.Confirmations.Policy;
        public async Task<ConfirmationResult> Confirm(ConfirmationPlan plan, CancellationToken ct = default)
        {
            var owner = TestCallers.Stand(os.Edge.Person("alice", "alice", brain), Standing.Owner);
            using var _ = os.Edge.Enter(owner);
            var immediate = await os.Get<IConfirmationRequests>(IConfirmationRequests.Of(brain)).Request(plan).ConfigureAwait(false);
            if (immediate is not null) { return immediate; }
            ConfirmationResult? resolved = null;
            await AsyncWait.EventuallyAsync(async () => (resolved = await os.Confirmations.Outcome(plan.Id).ConfigureAwait(false)) is not null, ct: ct).ConfigureAwait(false);
            return resolved!;
        }
        public Task Resolve(string planId, bool approve, CancellationToken ct = default) => os.Confirmations.Resolve(planId, approve, ConfirmationPrincipal.Person("alice"));
        public Task ResolveOption(string planId, int optionIndex, CancellationToken ct = default) => os.Confirmations.ResolveOption(planId, optionIndex, ConfirmationPrincipal.Person("alice"));
    }

    private sealed class StaticOptionsMonitor<T>(T currentValue) : IOptionsMonitor<T>
    {
        public T CurrentValue => currentValue;
        public T Get(string? name) => currentValue;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }
}
