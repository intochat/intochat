using System.Diagnostics;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Confirmation;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using DigitalBrain.Flows;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.Runtime.Orleans.Capabilities;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Tests.Support.Fakes;
using IntoChat.OS.Tests.Support.Fakes.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Modules.Apps.Tests.Integration.Flows;

// What the engineering-run facts share: a throwaway git repository with a bare origin, scripted stage ports, and a fixture that
// hosts the Catalog module with them. No model, no network and no real remote: the origin is a bare repository on disk.
internal sealed class EngineerRunsKit : IDisposable
{
    private readonly string _root;

    public EngineerRunsKit(string name)
    {
        _root = Path.Combine(Path.GetTempPath(), $"intochat-{name}-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_root);
    }

    public string Root => _root;

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
            {
                foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
                {
                    try { File.SetAttributes(file, FileAttributes.Normal); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }

                Directory.Delete(_root, recursive: true);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public (string BareOrigin, string Checkout, WorkTreeService WorkTree) CreateRepository(string subName)
    {
        var subRoot = Path.Combine(_root, subName);
        var bareOrigin = Path.Combine(subRoot, "origin.git");
        var checkout = Path.Combine(subRoot, "source-repo");
        var home = Path.Combine(subRoot, "home");
        Directory.CreateDirectory(bareOrigin);
        Directory.CreateDirectory(checkout);
        Directory.CreateDirectory(home);

        Git(bareOrigin, "init", "--bare", "--initial-branch=main");
        Git(checkout, "init", "--initial-branch=main");
        Git(checkout, "config", "user.name", "Repo Owner");
        Git(checkout, "config", "user.email", "owner@example.test");

        Directory.CreateDirectory(Path.Combine(checkout, "code"));
        File.WriteAllText(Path.Combine(checkout, "code", "Calculator.cs"), """
            namespace Demo;

            public static class Calculator
            {
                public static int Add(int a, int b) => a + b;
            }
            """);

        Git(checkout, "add", ".");
        Git(checkout, "commit", "-m", "Initial commit");
        Git(checkout, "remote", "add", "origin", bareOrigin);
        Git(checkout, "push", "-u", "origin", "main");

        var workTree = new WorkTreeService(options: new WorkTreeOptions
        {
            HomeDirectory = home,
            VerifyFormatting = false,
        });
        workTree.RegisterRepository(new RegisteredRepository("os", checkout, DefaultBaseBranch: "main"));
        return (bareOrigin, checkout, workTree);
    }

    public static string Git(string workingDirectory, params string[] args)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start git.");
        var stdout = proc.StandardOutput.ReadToEnd();
        var stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        if (proc.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', args)} failed ({proc.ExitCode}): {stderr}\n{stdout}");
        }

        return stdout;
    }

    internal sealed class Fixture(
        IWorkTree workTree,
        IWorkspaceSandbox buildVerifier,
        ILiveVerifier? liveVerifier,
        EngineerSpecialistScript? specialist = null,
        IEngineerPlanner? planner = null,
        IIdentityClient? identity = null) : BothRuntimesFixture
    {
        // The Engineer specialist runs on the shared agent engine, so the AI module and its conversations are hosted with the catalog.
        protected override IReadOnlyList<Type> Modules =>
            [.. CatalogFamily.Modules, typeof(IntoChat.OS.Modules.AI.AIModule), typeof(IntoChat.OS.Modules.Flutter.FlutterModule), typeof(FlowsFactsModule)];

        protected override void ConfigureSilo(IServiceCollection services)
        {
            services.AddJournalPayloads(typeof(IFlows).Assembly);
            services.AddJournalPayloads(typeof(AppsModule).Assembly);
            services.AddJournalPayloads(typeof(IntoChat.OS.Modules.AI.Agents.Context.Signals.ContextUpdated).Assembly);
            services.AddJournalPayloads(typeof(FlowStarted).Assembly);
            services.AddJournalPayloads(typeof(TestFlow).Assembly);
            services.TryAddSingleton(TimeProvider.System);
            Ports(services);
        }

        protected override void ConfigureTestOS(IServiceCollection services) => Ports(services);

        private void Ports(IServiceCollection services)
        {
            services.AddSingleton(workTree);
            // The model is scripted: each fact says what @engineer calls on its run. Without a script no seat has a turn to take.
            new FakeSet().Llm(specialist?.Script ?? LlmScript.New()).Apply(services);
            services.AddSingleton(planner ?? new OneTaskPlanner());
            services.AddSingleton<IEngineeringHarness>(new MultiplyHarness());
            services.AddSingleton(buildVerifier);
            // No verifier given: the product's own, registered as the catalog module registers it, with nothing configured.
            if (liveVerifier is not null) { services.AddSingleton(liveVerifier); }
            else { services.AddSingleton<ILiveVerifier, EngineerLiveVerifier>(); }
            services.AddSingleton<IWorktreeRoslyn>(_ => new WorktreeRoslynAnalyzer());
            if (identity is not null) { services.AddSingleton(identity); }
            services.AddEngineering();
        }
    }

    // The identity module as far as an engineering run asks it: who verifiably owns the brain. Nothing else is answered.
    internal sealed class BrainOwnerIdentity(string brain, string ownerPrincipal) : IIdentityClient
    {
        private Account Owner => new() { AccountId = "acct-" + ownerPrincipal, Name = ownerPrincipal, OwnerPrincipalId = ownerPrincipal };

        public Task<Account?> OwnerOfBrain(string brainId) => Task.FromResult(brainId == brain ? Owner : null);

        public Task<Member?> Membership(string brainScopeId, string principalId)
            => Task.FromResult(brainScopeId == brain && principalId == ownerPrincipal
                ? new Member { PrincipalId = ownerPrincipal, AccountId = Owner.AccountId, BrainId = brain, Role = MemberRole.Owner, DisplayName = ownerPrincipal }
                : null);

        public Task<Account?> ReadAccount(string accountId) => throw Unasked();
        public Task EnsureAccount(Account account) => throw Unasked();
        public Task<BrainProvision> CreateBrain(string accountId, string principalId, string operationId, string displayName, BrainKind kind) => throw Unasked();
        public Task<BrainProvision> EnsureBrain(Member owner) => throw Unasked();
        public Task<BrainProvision> ProvisionOwner(Member owner) => throw Unasked();
        public Task<bool> IsRegistered(string principalId) => throw Unasked();
        public Task<BrainProvision> RegisterPrincipal(string principalId, string displayName) => throw Unasked();
        public Task<BrainProvision?> CompleteRegistration(string principalId) => throw Unasked();
        public Task<BrainEntry[]> BrainsOf(string principalId) => throw Unasked();
        public Task<BrainKind> KindOf(string brainScopeId) => throw Unasked();
        public Task<bool> BrainExists(string brainScopeId) => throw Unasked();
        public Task<Member?> EnsureMember(Member member) => throw Unasked();
        public Task RemoveMember(string brainScopeId, string accountId) => throw Unasked();
        public Task RemovePrincipalMember(string brainScopeId, string principalId) => throw Unasked();
        public Task<CallDecision?> Authorize(Caller? caller, CallRequest request) => throw Unasked();
        public Task<Grant[]> ListGrants(string brainScopeId) => throw Unasked();
        public Task<Grant> GrantAsOwner(string brainId, Grant grant) => throw Unasked();
        public Task<Grant[]> GrantShipped(string brainScopeId, Grant[] grants) => throw Unasked();
        public Task RevokeAsOwner(string brainId, string grantId) => throw Unasked();
        [Obsolete("Use RevokeAsOwner with grantId")]
        public Task RevokeAsOwner(string brainId, string appId, string semanticTypeId, GrantMode mode) => throw Unasked();

        private static NotSupportedException Unasked() => new("an engineering run asks the identity module only who owns the brain");
    }

    // What @engineer writes when it implements the goal on one candidate; each candidate differs by a comment so two worktrees make
    // two commits.
    public static string Multiply(int candidate) => $$"""
        namespace Demo;

        public static class Calculator
        {
            public static int Add(int a, int b) => a + b;
            // Candidate {{candidate + 1}}
            public static int Multiply(int a, int b) => a * b;
        }
        """;

    // Where a run settles: it ended (with its reason), or it waits for a person, either at the approval gate or in work for the
    // plan's ratification. A run whose seats are working waits in work as well, and is not settled.
    public static Task<FlowView> Settled(IFlows flows, string flowId)
        => FlowTypeFacts.Eventually(
            () => flows.Read(flowId, TestContext.Current.CancellationToken),
            static v => v is { Status: FlowStatus.Failed, Detail.Length: > 0 } or { Status: FlowStatus.Completed or FlowStatus.Cancelled }
                || v is { Status: FlowStatus.Waiting, WaitingStep: not null and not EngineerFlow.Work }
                || v is { Status: FlowStatus.Waiting, WaitingStep: EngineerFlow.Work, ConfirmationPlanId: { } plan } && plan.StartsWith("plan:ratify:", StringComparison.Ordinal));

    // The product's own verifier asked with nothing to check against: no candidate host and no live endpoint. Its answer is the real one.
    public static EngineerLiveReport NoEnvironment()
    {
        using var verifier = new EngineerLiveVerifier();
        return verifier.VerifyLiveAsync(Path.GetTempPath(), "goal", ["code/Calculator.cs"], TestContext.Current.CancellationToken).GetAwaiter().GetResult();
    }

    // The run waits on work for a live environment once its seats ended: the flow says so with a repeated step, the waits-th time.
    public static async Task<FlowView> LiveWait(INeuronRuntime runtime, IFlows flows, string flowId, EngineerSpecialistScript specialist, int waits = 1)
    {
        var ct = TestContext.Current.CancellationToken;
        await FlowTypeFacts.Eventually(() => flows.Read(flowId, ct), _ => LiveWaitSteps(runtime, flowId).GetAwaiter().GetResult() >= waits);
        var view = (await flows.Read(flowId, ct))!;
        Assert.True(view is { Status: FlowStatus.Waiting, WaitingStep: EngineerFlow.Work, WaitingFor: WaitReason.External }, Describe(view, specialist));
        return view;
    }

    private static async Task<int> LiveWaitSteps(INeuronRuntime runtime, string flowId)
        => (await runtime.Signals<FlowStep>(FlowTypeFacts.Id(flowId), TestContext.Current.CancellationToken))
            .Count(static step => step is { Step: EngineerFlow.Work, Outcome: StepOutcome.Repeated }
                && (step.Detail ?? "").StartsWith("live-verify waits:", StringComparison.Ordinal)
                && (step.Detail ?? "").Contains("nothing was skipped", StringComparison.Ordinal));

    // The live recheck is a reminder of the flow; only the in-memory runtime's clock can be moved past it in a test. The index shows
    // the wait before the flow's turn has finished its own calls, so let that turn end first or its in-flight call times out.
    public static async Task Recheck(INeuronRuntime runtime)
    {
        await runtime.Idle();
        await runtime.Elapse(EngineerFlow.LiveEnvironmentRecheck + TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken);
    }

    // The happy path for one candidate of another run, on the same script: seats of runs started one after another take their
    // turns in order.
    public static EngineerSpecialistScript ThenImplementsMultiply(EngineerSpecialistScript script, string runKey)
    {
        const string path = "code/Calculator.cs";
        return script
            .Call(EngineerSpecialistScript.Worktree + "write_file", new { key = runKey, candidate = 0, path, content = Multiply(0) })
            .Call(EngineerSpecialistScript.Workbench + "commit", new { key = runKey, candidate = 0, summary = "Added Multiply." })
            .Call(EngineerSpecialistScript.Workbench + "build", new { key = runKey, candidate = 0 })
            .Call(EngineerSpecialistScript.Workbench + "verify_live", new { key = runKey, candidate = 0 })
            .Call(EngineerSpecialistScript.Workbench + "self_review", new { key = runKey, candidate = 0 })
            .Call(EngineerSpecialistScript.Workbench + "request_approval", new { key = runKey, candidate = 0 })
            .Done("Added Multiply.");
    }

    // The run's persisted state, as the flow saved it.
    public static async Task<EngineerRun> Run(INeuronRuntime runtime, string flowId)
        => JsonSerializer.Deserialize<EngineerRun>((await runtime.Get<IFlowStarter>(FlowTypeFacts.Id(flowId)).Head()).InnerJson, EngineerFlow.Json)!;

    public static IConfirmationInbox Inbox(INeuronRuntime runtime)
        => runtime.Get<IConfirmationInbox>(new NeuronId(runtime.Brain, "runtime.confirmations", IConfirmations.ConfirmationsNeuronKey));

    public static async Task<ConfirmationPlan> Plan(INeuronRuntime runtime, string planId)
        => Assert.Single((await Inbox(runtime).Read()).Pending, pending => pending.PlanId == planId).Plan;

    // A run that ended: completed, cancelled, or failed with its reason.
    public static Task<FlowView> Ended(IFlows flows, string flowId)
        => FlowTypeFacts.Eventually(
            () => flows.Read(flowId, TestContext.Current.CancellationToken),
            static v => v is { Status: FlowStatus.Failed, Detail.Length: > 0 } or { Status: FlowStatus.Completed or FlowStatus.Cancelled });

    // What a failed assertion says about the run: where the flow stands and what each scripted call answered.
    public static string Describe(FlowView view, EngineerSpecialistScript? specialist = null)
        => $"{view.Status} at {view.WaitingStep ?? view.Current}: {view.Detail}" + Environment.NewLine
            + string.Join(Environment.NewLine, (specialist?.Script.Calls ?? []).Select(static call => $"{call.Name} -> {call.ResultText}"));

    // The happy path of a run with the given candidates: each seat writes Multiply, commits, builds, verifies live, self-reviews and
    // asks for approval, then ends its turn. Seats run one after another, so the script is each seat's turns in order.
    public static EngineerSpecialistScript ImplementsMultiply(string runKey, int candidates = 1)
    {
        var script = new EngineerSpecialistScript(runKey);
        for (var candidate = 0; candidate < candidates; candidate++)
        {
            script.Implements(candidate, "code/Calculator.cs", Multiply(candidate), "Added Multiply.").Done("Added Multiply.");
        }

        return script;
    }

    // Plans as OneTaskPlanner once released: a fact whose run key is chosen by the code under test (Ino's ProposeChange) scripts
    // the seat after it learns the key, and only then lets the run plan and seat @engineer.
    internal sealed class GatedPlanner : IEngineerPlanner
    {
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Release() => _released.TrySetResult();

        public async Task<EngineerTaskPlan> PlanAsync(string repositoryId, string goal, IReadOnlyList<string> allowedExtensions, int maxChangedFiles, CancellationToken ct = default)
        {
            await _released.Task.WaitAsync(ct).ConfigureAwait(false);
            return await new OneTaskPlanner().PlanAsync(repositoryId, goal, allowedExtensions, maxChangedFiles, ct).ConfigureAwait(false);
        }
    }

    internal sealed class OneTaskPlanner : IEngineerPlanner
    {
        public Task<EngineerTaskPlan> PlanAsync(
            string repositoryId,
            string goal,
            IReadOnlyList<string> allowedExtensions,
            int maxChangedFiles,
            CancellationToken ct = default)
            => Task.FromResult(new EngineerTaskPlan(
                Goal: goal,
                ArchitectureSummary: "Update Calculator.cs.",
                CriticReview: "Approved.",
                Transcript: [],
                Tasks:
                [
                    new(
                        Id: "t1",
                        Title: "Implement Multiply",
                        Language: "csharp",
                        TargetFiles: ["code/Calculator.cs"],
                        DependsOn: [],
                        Instructions: "Add Multiply(int a, int b) to Calculator."),
                ]));
    }

    // Writes one Multiply method per worktree; each candidate differs by a comment so two worktrees make two commits.
    internal sealed class MultiplyHarness : IEngineeringHarness
    {
        public EngineeringHarnessKind Kind => EngineeringHarnessKind.InoNative;

        public Task<bool> IsAvailableAsync(CancellationToken ct = default) => Task.FromResult(true);

        public async Task<EngineeringHarnessResult> ExecuteAsync(
            EngineeringHarnessRequest request,
            Func<OperationProgressed, Task>? onProgress = null,
            CancellationToken ct = default)
        {
            await File.WriteAllTextAsync(
                Path.Combine(request.WorktreePath, "code", "Calculator.cs"),
                $$"""
                namespace Demo;

                public static class Calculator
                {
                    public static int Add(int a, int b) => a + b;
                    // Candidate {{request.InstanceIndex + 1}}
                    public static int Multiply(int a, int b) => a * b;
                }
                """,
                ct).ConfigureAwait(false);

            var slices = (request.RatifiedPlan?.Slices ?? [])
                .Select(static s => s with { Status = "completed", Percent = 100 })
                .ToArray();
            return new EngineeringHarnessResult(
                Succeeded: true,
                Harness: EngineeringHarnessKind.InoNative,
                Summary: "Added Multiply.",
                ModelId: "scripted-model",
                TouchedFiles: ["code/Calculator.cs"],
                DeletedFiles: [],
                CompletedSlices: slices,
                ProgressEvents: []);
        }
    }

    internal sealed class CountingBuildVerifier : IWorkspaceSandbox
    {
        public WorkspaceSandboxKind Kind => WorkspaceSandboxKind.LocalSlot;

        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public Task<EngineerBuildReport?> Build(string worktreePath, IReadOnlyList<string> changedFiles, CancellationToken ct)
        {
            Interlocked.Increment(ref _calls);
            return Task.FromResult<EngineerBuildReport?>(new EngineerBuildReport(true, true, true, true, 4, 0, 0, 0, [], 10, "Build & tests passed."));
        }
    }

    // Answers with what the fact scripts; green unless told otherwise.
    internal sealed class ScriptedLiveVerifier : ILiveVerifier
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public Func<EngineerLiveReport> Answer { get; set; } = Green;

        public Task<EngineerLiveReport> VerifyLiveAsync(string worktreePath, string goal, IReadOnlyList<string> changedFiles, CancellationToken ct = default)
        {
            Interlocked.Increment(ref _calls);
            return Task.FromResult(Answer());
        }

        public static EngineerLiveReport Green()
            => new(true, true, true, true, 0, 0, 0, 0, [], [], "Live verify green.");
    }

    // A verifier that also says whether a live environment is configured, as the product's own does, and can be switched.
    internal sealed class EnvironmentLiveVerifier : ILiveVerifier, ILiveEnvironment
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public bool Configured { get; set; } = true;

        public Func<EngineerLiveReport> Answer { get; set; } = ScriptedLiveVerifier.Green;

        public Task<EngineerLiveReport> VerifyLiveAsync(string worktreePath, string goal, IReadOnlyList<string> changedFiles, CancellationToken ct = default)
        {
            Interlocked.Increment(ref _calls);
            return Task.FromResult(Answer());
        }
    }

    // The real worktree service, with a push that can be made to fail as a network error does.
    internal sealed class FaultingWorkTree(IWorkTree inner) : IWorkTree
    {
        public bool FailPush { get; set; }

        public int PushAttempts { get; private set; }

        public IReadOnlyList<RegisteredRepository> ListRepositories() => inner.ListRepositories();
        public void RegisterRepository(RegisteredRepository repository) => inner.RegisterRepository(repository);
        public RegisteredRepository ResolveRepository(RepositoryId repositoryId) => inner.ResolveRepository(repositoryId);
        public Task<WorkTreeLease> PrepareAsync(RepositoryId repositoryId, string runId, string goal, BranchName? baseBranch = null, CancellationToken ct = default)
            => inner.PrepareAsync(repositoryId, runId, goal, baseBranch, ct);
        public Task<IReadOnlyList<WorkTreeLease>> PrepareParallelAsync(RepositoryId repositoryId, string runId, string goal, int instanceCount, BranchName? baseBranch = null, CancellationToken ct = default)
            => inner.PrepareParallelAsync(repositoryId, runId, goal, instanceCount, baseBranch, ct);
        public Task<ChangeSet> VerifyAndCommitAsync(WorkTreeLease lease, string commitMessage, CancellationToken ct = default)
            => inner.VerifyAndCommitAsync(lease, commitMessage, ct);
        public Task<ChangeSet> VerifyAndAmendAsync(WorkTreeLease lease, CommitSha expectedPreviousHead, string commitMessage, CancellationToken ct = default)
            => inner.VerifyAndAmendAsync(lease, expectedPreviousHead, commitMessage, ct);
        public Task<string?> CreateDraftPullRequestAsync(WorkTreeLease lease, string prTitle, string prBody, CancellationToken ct = default)
            => inner.CreateDraftPullRequestAsync(lease, prTitle, prBody, ct);
        public Task<PublishedPrResult> PublishAsync(WorkTreeLease lease, CommitSha approvedSha, string prTitle, string prBody, CancellationToken ct = default)
            => inner.PublishAsync(lease, approvedSha, prTitle, prBody, ct);
        public Task CleanupAsync(WorkTreeLease lease, CancellationToken ct = default) => inner.CleanupAsync(lease, ct);
        public Task CleanupParallelAsync(IReadOnlyList<WorkTreeLease> leases, CancellationToken ct = default) => inner.CleanupParallelAsync(leases, ct);

        public Task<string> PushAsync(WorkTreeLease lease, CommitSha approvedSha, CancellationToken ct = default)
        {
            PushAttempts++;
            return FailPush
                ? throw new IOException("fatal: unable to access the remote: could not resolve host")
                : inner.PushAsync(lease, approvedSha, ct);
        }
    }
}
