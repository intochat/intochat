using System.Diagnostics;
using System.Net;
using System.Security;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Confirmation;
using DigitalBrain.Flows;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Apps.Tasks;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps.Flows;
using IntoChat.OS.Modules.Apps.Trace;
using IntoChat.OS.Modules.Microsoft.GitHub.WorkTree;
using IntoChat.OS.Modules.Microsoft.Playwright;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Modules.UI;
using IntoChat.OS.Tests;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Apps.Tests.Unit.Flows;

public sealed class EngineerPipelineAndWorkTreeFacts : IDisposable
{
    private readonly string _root;

    public EngineerPipelineAndWorkTreeFacts()
    {
        _root = Path.Combine(Path.GetTempPath(), "engineer-facts-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_root);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
            {
                foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
                {
                    try { File.SetAttributes(file, FileAttributes.Normal); } catch { }
                }

                Directory.Delete(_root, recursive: true);
            }
        }
        catch
        {
        }
    }

    private (string BareOriginPath, string SourceCheckoutPath, string HomeDir) CreateBareOriginAndCheckout(string subName)
    {
        var subRoot = Path.Combine(_root, subName);
        var bareOrigin = Path.Combine(subRoot, "origin.git");
        var checkout = Path.Combine(subRoot, "source-repo");
        var home = Path.Combine(subRoot, "home");
        Directory.CreateDirectory(bareOrigin);
        Directory.CreateDirectory(checkout);
        Directory.CreateDirectory(home);

        RunGit(bareOrigin, ["init", "--bare", "--initial-branch=main"]);
        RunGit(checkout, ["init", "--initial-branch=main"]);
        RunGit(checkout, ["config", "user.name", "Repo Owner"]);
        RunGit(checkout, ["config", "user.email", "owner@example.test"]);

        Directory.CreateDirectory(Path.Combine(checkout, "code"));
        File.WriteAllText(Path.Combine(checkout, "code", "Calculator.cs"), """
            namespace Demo;

            public static class Calculator
            {
                public static int Add(int a, int b) => a + b;
            }
            """);

        RunGit(checkout, ["add", "."]);
        RunGit(checkout, ["commit", "-m", "Initial commit"]);
        RunGit(checkout, ["remote", "add", "origin", bareOrigin]);
        RunGit(checkout, ["push", "-u", "origin", "main"]);

        return (bareOrigin, checkout, home);
    }

    [Theory]
    [InlineData(WorkTreeBackendKind.LocalGit)]
    [InlineData(WorkTreeBackendKind.ContainerVolume)]
    public async Task WorkTreeServiceSupportsNParallelIsolatedLeasesAcrossLocalGitAndContainerVolume(WorkTreeBackendKind backend)
    {
        var (bareOrigin, checkout, home) = CreateBareOriginAndCheckout($"parallel-{backend}");
        var volumeRoot = Path.Combine(_root, $"volumes-{backend}");

        var service = new WorkTreeService(options: new WorkTreeOptions
        {
            HomeDirectory = home,
            VolumeMountRoot = volumeRoot,
            Backend = backend,
        });

        var repoEntry = backend == WorkTreeBackendKind.ContainerVolume
            ? new RegisteredRepository("os", checkout, DefaultBaseBranch: "main", RemoteCloneUrl: bareOrigin)
            : new RegisteredRepository("os", checkout, DefaultBaseBranch: "main");
        service.RegisterRepository(repoEntry);

        // Long runId (> 8 chars) proves parallel branches never collide after shortRun truncation
        var leases = await service.PrepareParallelAsync(RepositoryId.Parse("os"), "longrunidentifier99", "Add parallel helpers", instanceCount: 3, ct: Ct);

        Assert.Equal(3, leases.Count);
        Assert.Equal(3, leases.Select(static l => l.EffectiveLeaseId).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(3, leases.Select(static l => l.TreePath).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(3, leases.Select(static l => l.BranchName).Distinct(StringComparer.Ordinal).Count());

        for (var i = 0; i < leases.Count; i++)
        {
            var lease = leases[i];
            Assert.Equal(i, lease.InstanceIndex);
            Assert.Equal(backend, lease.Backend);
            Assert.EndsWith($"-w{i + 1}", lease.BranchName, StringComparison.Ordinal);
            if (backend == WorkTreeBackendKind.ContainerVolume)
            {
                Assert.NotNull(lease.VolumeId);
                Assert.StartsWith(Path.GetFullPath(volumeRoot), Path.GetFullPath(lease.TreePath), StringComparison.OrdinalIgnoreCase);
            }

            await WorkTreeService.VerifyTripleGitLockAsync(lease, Ct);
            await File.WriteAllTextAsync(Path.Combine(lease.TreePath, "code", "Calculator.cs"), $$"""
                namespace Demo;

                public static class Calculator
                {
                    public static int Add(int a, int b) => a + b;
                    public static int Candidate{{i}}(int x) => x + {{i + 1}};
                }
                """, Ct);
        }

        var commits = await Task.WhenAll(leases.Select((l, idx) =>
            service.VerifyAndCommitAsync(l, $"feat(ino): Candidate {idx} edit", Ct)));
        Assert.Equal(3, commits.Select(static c => c.Commit.Value).Distinct(StringComparer.Ordinal).Count());

        // Publish winning candidate #1 to bare origin
        var pushedRef = await service.PushAsync(leases[1], commits[1].Commit, Ct);
        Assert.Equal($"refs/heads/{leases[1].BranchName}", pushedRef);
        Assert.Equal(commits[1].Commit.Value, RunGit(bareOrigin, ["rev-parse", pushedRef]).Trim());

        // Idempotent cleanup of all 3 parallel leases
        await service.CleanupParallelAsync(leases, Ct);
        await service.CleanupParallelAsync(leases, Ct);
        Assert.All(leases, static l => Assert.False(Directory.Exists(l.TreePath)));
    }

    [Fact]
    public void EngineerTaskPlanValidatesTopologicalDagAndRejectsCyclesAndFileBudgetViolations()
    {
        var valid = new EngineerTaskPlan(
            Goal: "Build feature",
            ArchitectureSummary: "Clean DDD",
            CriticReview: "Safe",
            Transcript: [new("User", "user", "Goal", "Build feature")],
            Tasks:
            [
                new("t2", "Second step", "dart", ["ui/widget.dart"], ["t1"], "Align widget"),
                new("t1", "First step", "csharp", ["code/Domain.cs"], [], "Add domain"),
            ]);

        Assert.Null(valid.Validate(maxChangedFiles: 5));
        Assert.Equal(["t1", "t2"], valid.TopologicalOrder().Select(static t => t.Id));

        var cyclic = valid with
        {
            Tasks =
            [
                new("a", "Step A", "csharp", ["code/A.cs"], ["b"], "A"),
                new("b", "Step B", "csharp", ["code/B.cs"], ["a"], "B"),
            ],
        };
        Assert.Contains("cycle", cyclic.Validate(5), StringComparison.OrdinalIgnoreCase);

        var overBudget = valid with
        {
            Tasks =
            [
                new("only", "Too many files", "csharp", ["code/F1.cs", "code/F2.cs", "code/F3.cs"], [], "Edit"),
            ],
        };
        Assert.Contains("exceeding the policy maximum of 2", overBudget.Validate(maxChangedFiles: 2), StringComparison.Ordinal);
    }

    [Fact]
    public void EngineerRunEnforcesImmutableHumanShaBoundPublishInvariants()
    {
        foreach (var prop in typeof(EngineerRun).GetProperties())
        {
            Assert.True(prop.SetMethod is null || !prop.SetMethod.IsPublic, $"EngineerRun.{prop.Name} must not have a public setter.");
        }

        var sha = CommitSha.Parse(new string('d', 40));
        var lease = new WorkTreeLease("r1", "os", "/repo", "/wt/0", "/repo/.git/wt/0", new string('c', 64), "main", new string('0', 40), "ino/feat-r1", "intochat/os", "https://github.com/intochat/os.git");
        var plan = new EngineerTaskPlan("Goal", "Arch", "Critic", [], [new("t1", "Task", "csharp", ["code/Calculator.cs"], [], "Do")]);
        var commit = ChangeSet.FromDiff(sha, [RepoPath.Parse("code/Calculator.cs")], "--- a/code/Calculator.cs\n+++ b/code/Calculator.cs\n@@ -1 +1 @@\n-a\n+b\n");
        var buildOk = new EngineerBuildReport(true, true, true, true, 5, 0, 0, 0, [], 100, "OK");
        var liveOk = new EngineerLiveReport(true, true, true, true, 0, 0, 0, 0, [], [], "OK");

        var ready = EngineerRun.Start("r1", RepositoryId.Parse("os"), "Goal", instanceCount: 1)
            .WithPlan(plan)
            .WithLeases("r1", [lease])
            .WithUpdatedInstances([new EngineerInstance(0, lease, ["t1"], new CoderEdit("Done", "m", [RepoPath.Parse("code/Calculator.cs")]), [], commit, buildOk, liveOk, "verified")], 0)
            .WithApprovalPending("app:engineer:r1:" + sha.Value, DateTimeOffset.UtcNow.AddHours(24));

        var agent = ConfirmationPrincipal.Agent("ino");
        var human = ConfirmationPrincipal.Person("person-1");

        Assert.Throws<SecurityException>(() => ready.EnsureCanPublish(
            new ConfirmationResult("p", ConfirmationOutcome.Approved, ConfirmationDenyReason.None, Skipped: false) { Approver = agent },
            sha));

        Assert.Equal("person-1", ready.EnsureCanPublish(
            new ConfirmationResult("p", ConfirmationOutcome.Approved, ConfirmationDenyReason.None, Skipped: false) { Approver = human },
            sha));
    }

    [Fact]
    public async Task EngineerBuildVerifierRunsEveryLeasedCommandConfinedWithoutNetwork()
    {
        var (bareOrigin, checkout, home) = CreateBareOriginAndCheckout("sbx-verifier");
        var workTree = new WorkTreeService(options: new WorkTreeOptions
        {
            HomeDirectory = home,
            Backend = WorkTreeBackendKind.ContainerVolume,
            VolumeMountRoot = Path.Combine(_root, "sbx-verifier-volumes"),
        });
        workTree.RegisterRepository(new RegisteredRepository("os", checkout, DefaultBaseBranch: "main", RemoteCloneUrl: bareOrigin));

        var lease = await workTree.PrepareAsync(RepositoryId.Parse("os"), "verifyvol1", "Verify container sandbox routing", null, Ct);
        await File.WriteAllTextAsync(
            Path.Combine(lease.WorkspacePath, "code", "Calc.csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>",
            Ct);
        Directory.CreateDirectory(Path.Combine(lease.WorkspacePath, "ui", "lib"));
        await File.WriteAllTextAsync(Path.Combine(lease.WorkspacePath, "ui", "pubspec.yaml"), "name: demo_ui\n", Ct);
        await File.WriteAllTextAsync(Path.Combine(lease.WorkspacePath, "ui", "lib", "badge.dart"), "class Badge {}\n", Ct);

        var runner = new ScriptedConfinedRunner("Build succeeded.\n    0 Warning(s)\n    0 Error(s)");
        var verifier = new EngineerBuildVerifier(configuration: null, confinedRunner: runner);

        var report = await verifier.VerifyAsync(lease, ["code/Calculator.cs", "ui/lib/badge.dart"], Ct);

        Assert.True(report.Succeeded, report.Summary);
        Assert.True(report.DotnetBuildPassed);
        Assert.True(report.FlutterAnalyzePassed);
        Assert.Equal(2, runner.Specs.Count);
        var root = Path.GetFullPath(lease.WorkspacePath).TrimEnd(Path.DirectorySeparatorChar);
        Assert.All(runner.Specs, spec =>
        {
            Assert.Equal(NetworkPolicy.None, spec.Network);
            Assert.Contains(root, spec.ReadWritePaths);
        });

        Assert.Equal("dotnet", Path.GetFileNameWithoutExtension(runner.Specs[0].ExecutablePath));
        Assert.Contains(runner.Specs[0].Arguments, static a => a.Replace('\\', '/').EndsWith("code/Calc.csproj", StringComparison.Ordinal));
        Assert.Equal(root, runner.Specs[0].WorkingDirectory);

        Assert.Equal("flutter", Path.GetFileNameWithoutExtension(runner.Specs[1].ExecutablePath));
        Assert.Equal(["analyze", "--no-pub"], runner.Specs[1].Arguments);
        Assert.Equal(Path.Combine(root, "ui"), runner.Specs[1].WorkingDirectory);

        await workTree.CleanupAsync(lease, Ct);
    }

    [Fact]
    public async Task EngineerPlannerRunsDistinctArchitectAndCriticTurnsAndRefinesTaskPlan()
    {
        var seenPrompts = new List<string>();
        var turns = new Queue<Func<InferenceRequest, AiMessage>>(
        [
            req =>
            {
                var prompt = string.Join("\n", req.Messages.SelectMany(static m => m.Content.OfType<AiText>()).Select(static t => t.Text));
                seenPrompts.Add(prompt);
                Assert.Contains("ARCHITECT", prompt, StringComparison.Ordinal);
                return new AiMessage("assistant",
                [
                    new AiText("""
                        {
                          "goal": "Add Subtract and Clamp to Calculator",
                          "architectureSummary": "Architect draft: split Subtract and Clamp into sequential Roslyn AST steps.",
                          "tasks": [
                            { "id": "t1-subtract", "title": "Draft Subtract", "language": "csharp", "targetFiles": ["code/Calculator.cs"], "dependsOn": [], "instructions": "Add Subtract" }
                          ]
                        }
                        """),
                ]);
            },
            req =>
            {
                var prompt = string.Join("\n", req.Messages.SelectMany(static m => m.Content.OfType<AiText>()).Select(static t => t.Text));
                seenPrompts.Add(prompt);
                Assert.Contains("CRITIC", prompt, StringComparison.Ordinal);
                Assert.Contains("Architect draft: split Subtract and Clamp", prompt, StringComparison.Ordinal);
                return new AiMessage("assistant",
                [
                    new AiText("""
                        {
                          "goal": "Add Subtract and Clamp to Calculator",
                          "architectureSummary": "Refined DDD worktree plan across Calculator.cs within 5-file policy.",
                          "criticReview": "Critic verified HouseRules, zero swallowed exceptions, and added dependent t2-clamp task.",
                          "tasks": [
                            { "id": "t1-subtract", "title": "Implement Subtract via Roslyn AST", "language": "csharp", "targetFiles": ["code/Calculator.cs"], "dependsOn": [], "instructions": "Add Subtract(int a, int b)" },
                            { "id": "t2-clamp", "title": "Implement Clamp with min/max bounds", "language": "csharp", "targetFiles": ["code/Calculator.cs"], "dependsOn": ["t1-subtract"], "instructions": "Add Clamp(int v, int min, int max)" }
                          ]
                        }
                        """),
                ]);
            },
        ]);

        await using var sp = new ServiceCollection()
            .AddSingleton<IModelInference>(new QueueInference(turns))
            .AddSingleton<IModelRoleClients, ModelRoleClients>()
            .BuildServiceProvider();
        var planner = new EngineerPlanner(sp);

        var plan = await planner.PlanAsync("os", "Add Subtract and Clamp to Calculator", [".cs", ".dart"], 5, Ct);

        Assert.Equal(2, seenPrompts.Count);
        Assert.Null(plan.Validate(5));
        Assert.Equal(["t1-subtract", "t2-clamp"], plan.TopologicalOrder().Select(static t => t.Id));
        Assert.Contains("Critic verified HouseRules", plan.CriticReview, StringComparison.Ordinal);
        Assert.Contains(plan.Transcript, static t => t.Role == "user");
        Assert.Contains(plan.Transcript, static t => t.Role == "architect");
        Assert.Contains(plan.Transcript, static t => t.Role == "critic");
    }

    [Fact]
    public async Task EngineerLiveVerifierAuditsOpenTelemetryErrorSpansTraceReaderAndLiveScreenHealth()
    {
        var treeDir = Path.Combine(_root, "live-verify-wt");
        Directory.CreateDirectory(treeDir);

        var liveConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["IntoChatOS:Engineer:LiveBaseUrl"] = "http://127.0.0.1:19877",
            })
            .Build();
        var liveHttp = new StubHttpClientFactory(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var verifier = new EngineerLiveVerifier(configuration: liveConfig, httpClientFactory: liveHttp);
        var cleanTrace = new FakeTraceReader(
        [
            new TraceEntry("owner/flow.engineer/r1", 1, "flow.started", DateTimeOffset.UtcNow, "trace-clean", null, "{\"title\":\"Run\"}"),
            new TraceEntry("owner/flow.engineer/r1", 2, "flow.step", DateTimeOffset.UtcNow, "trace-clean", "1", "{\"step\":\"live-verify\"}"),
        ]);
        var healthyScreen = new FakeVerifyScreen(
            JsonDocument.Parse("""{"kind":"appShell","children":[{"kind":"banner","tone":"info","title":"Healthy"}]}""").RootElement.Clone());

        var healthyReport = await verifier.VerifyLiveAsync(new LiveVerificationRequest(treeDir, "Verify healthy telemetry and screen", ["code/Calculator.cs"], TraceId: "trace-clean", TraceReader: cleanTrace, Screens: [("app.engineer", healthyScreen)]), Ct);

        Assert.True(healthyReport.Succeeded, healthyReport.Summary);
        Assert.Equal(0, healthyReport.ErrorSpanCount);
        Assert.Equal(0, healthyReport.ErrorLogCount);
        Assert.Contains(healthyReport.Probes, static p => p.Name == "otel-activity-spans" && p.Passed);
        Assert.Contains(healthyReport.Probes, static p => p.Name == "brain-trace-reader" && p.Passed);
        Assert.Contains(healthyReport.Probes, static p => p.Name == "mcp-screen-app.engineer" && p.Passed);

        // Emit an OpenTelemetry Error span and an error UI banner: EngineerLiveVerifier must fail and report both!
        verifier.ClearCapturedSpans();
        using (var errSpan = EngineerTelemetry.Source.StartActivity("engineer.synthetic-error"))
        {
            errSpan?.SetTag("brain.trace_id", "trace-bad");
            errSpan?.SetStatus(ActivityStatusCode.Error, "Simulated telemetry failure");
        }

        var errorScreen = new FakeVerifyScreen(
            JsonDocument.Parse("""{"kind":"appShell","children":[{"kind":"infoBar","tone":"error","title":"Crash"}]}""").RootElement.Clone());

        var failingReport = await verifier.VerifyLiveAsync(new LiveVerificationRequest(treeDir, "Verify error span and error node detection", ["code/Calculator.cs"], TraceId: "trace-bad", TraceReader: cleanTrace, Screens: [("app.engineer", errorScreen)]), Ct);

        Assert.False(failingReport.Succeeded);
        Assert.True(failingReport.ErrorSpanCount >= 1);
        Assert.True(failingReport.ErrorLogCount >= 1);
        Assert.False(failingReport.McpProbesPassed);
        Assert.Contains(failingReport.Probes, static p => p.Name == "otel-activity-spans" && !p.Passed);
        Assert.Contains(failingReport.Probes, static p => p.Name == "mcp-screen-app.engineer" && !p.Passed);
    }

    [Fact]
    public async Task EngineerLiveVerifierIgnoresErrorSpansOfOtherTraces()
    {
        var treeDir = Path.Combine(_root, "live-verify-other-trace");
        Directory.CreateDirectory(treeDir);

        var liveConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["IntoChatOS:Engineer:LiveBaseUrl"] = "http://127.0.0.1:19877",
            })
            .Build();
        var liveHttp = new StubHttpClientFactory(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var verifier = new EngineerLiveVerifier(configuration: liveConfig, httpClientFactory: liveHttp);
        var cleanTrace = new FakeTraceReader(
        [
            new TraceEntry("owner/flow.engineer/r2", 1, "flow.started", DateTimeOffset.UtcNow, "trace-mine", null, "{\"title\":\"Run\"}"),
        ]);
        var healthyScreen = new FakeVerifyScreen(
            JsonDocument.Parse("""{"kind":"appShell","children":[{"kind":"banner","tone":"info","title":"Healthy"}]}""").RootElement.Clone());

        // Another brain's call fails in the same process (another agent, another test): its error span carries its own trace.
        verifier.ClearCapturedSpans();
        using (var other = EngineerTelemetry.Source.StartActivity("engineer.unrelated-failure"))
        {
            other?.SetTag("brain.trace_id", "trace-someone-else");
            other?.SetStatus(ActivityStatusCode.Error, "Unrelated failure");
        }

        var report = await verifier.VerifyLiveAsync(new LiveVerificationRequest(treeDir, "Verify only this run's spans count", ["code/Calculator.cs"], TraceId: "trace-mine", TraceReader: cleanTrace, Screens: [("app.engineer", healthyScreen)]), Ct);

        Assert.True(report.Succeeded, report.Summary);
        Assert.Equal(0, report.ErrorSpanCount);
    }

    [Fact]
    public void EngineerCandidateScoreAndTournamentRankingSelectHighestPassingCleanCandidateAndTieBreakBySmallestDiff()
    {
        var shaFail = CommitSha.Parse(new string('1', 40));
        var shaLarge = CommitSha.Parse(new string('2', 40));
        var shaCleanSmall = CommitSha.Parse(new string('3', 40));

        var lease0 = new WorkTreeLease("run-t", "os", "/repo", "/wt/0", "/repo/.git/wt/0", new string('a', 64), "main", new string('0', 40), "ino/os-runt-w1", InstanceIndex: 0);
        var lease1 = new WorkTreeLease("run-t", "os", "/repo", "/wt/1", "/repo/.git/wt/1", new string('b', 64), "main", new string('0', 40), "ino/os-runt-w2", InstanceIndex: 1);
        var lease2 = new WorkTreeLease("run-t", "os", "/repo", "/wt/2", "/repo/.git/wt/2", new string('c', 64), "main", new string('0', 40), "ino/os-runt-w3", InstanceIndex: 2);

        var file = RepoPath.Parse("code/Calculator.cs");
        var diffTiny = "--- a/code/Calculator.cs\n+++ b/code/Calculator.cs\n@@ -1 +1,2 @@\n public static class Calculator {}\n+// broken\n";
        var diffLarge = string.Join('\n', ["--- a/code/Calculator.cs", "+++ b/code/Calculator.cs", "@@ -1 +1,18 @@", .. Enumerable.Range(1, 18).Select(static n => $"+public static int M{n}() => {n};")]);
        var diffSmall = "--- a/code/Calculator.cs\n+++ b/code/Calculator.cs\n@@ -1 +1,4 @@\n+public static int Sub(int a, int b) => a - b;\n+public static int Abs(int x) => x < 0 ? -x : x;\n+public static int Sign(int x) => Math.Sign(x);\n";

        var commit0 = ChangeSet.FromDiff(shaFail, [file], diffTiny);
        var commit1 = ChangeSet.FromDiff(shaLarge, [file], diffLarge);
        var commit2 = ChangeSet.FromDiff(shaCleanSmall, [file], diffSmall);

        var buildFail = new EngineerBuildReport(false, false, true, false, 0, 1, 0, 2, ["CS1002: ; expected"], 40, "Build failed");
        var buildPass = new EngineerBuildReport(true, true, true, true, 14, 0, 0, 0, [], 80, "Build & tests green");
        var livePass = new EngineerLiveReport(true, true, true, true, 0, 0, 0, 0, [], [], "Live verify green");

        var c0 = new EngineerInstance(0, lease0, ["t1"], new CoderEdit("Attempt 0", "m", [file]), [], commit0, buildFail, null, "failed", "Build failed").WithComputedScore();
        var c1 = new EngineerInstance(1, lease1, ["t1"], new CoderEdit("Attempt 1", "m", [file]), [], commit1, buildPass, livePass, "verified").WithComputedScore();
        var c2 = new EngineerInstance(2, lease2, ["t1"], new CoderEdit("Attempt 2", "m", [file]), [], commit2, buildPass, livePass, "verified").WithComputedScore();

        Assert.False(c0.EffectiveScore.AllGatesPassed);
        Assert.True(c1.EffectiveScore.AllGatesPassed);
        Assert.True(c2.EffectiveScore.AllGatesPassed);
        Assert.True(c2.EffectiveScore.TotalScore > c1.EffectiveScore.TotalScore);
        Assert.True(c1.EffectiveScore.TotalScore > c0.EffectiveScore.TotalScore);

        var plan = new EngineerTaskPlan("Goal", "Arch", "Critic", [], [new("t1", "Task", "csharp", ["code/Calculator.cs"], [], "Do")]);
        var run = EngineerRun.Start("run-t", RepositoryId.Parse("os"), "Goal", instanceCount: 3)
            .WithPlan(plan)
            .WithLeases("run-t", [lease0, lease1, lease2])
            .WithUpdatedInstances([c0, c1, c2]);

        // Candidate 2 (w3) has highest passing score & smallest clean diff -> automatically selected!
        Assert.Equal(2, run.SelectedCandidateIndex);
        var ranked = run.RankCandidates();
        Assert.Equal(3, ranked.Length);
        Assert.Equal(3, ranked.Single(static r => r.InstanceIndex == 0).Rank);
        Assert.Equal(2, ranked.Single(static r => r.InstanceIndex == 1).Rank);
        Assert.Equal(1, ranked.Single(static r => r.InstanceIndex == 2).Rank);
        Assert.True(ranked.Single(static r => r.InstanceIndex == 2).IsSelected);

        // Promoting failed candidate 0 is refused; promoting passing candidate 1 succeeds!
        Assert.Throws<InvalidOperationException>(() => run.SelectCandidate(0));
        var promoted1 = run.SelectCandidate(1);
        Assert.Equal(1, promoted1.SelectedCandidateIndex);
        Assert.Equal(shaLarge, promoted1.SelectedInstance!.Commit!.Commit);
    }

    [Fact]
    public void NoOverlappingFileSlicesRuleRefusesParallelOverlapAndAllowsSequentialWaveDependencies()
    {
        var overlappingSameWave = new[]
        {
            new EngineerTaskSlice("s1", "Edit Calculator A", ["code/Calculator.cs"], [], AssignedAgentKey: "ino.slice-1"),
            new EngineerTaskSlice("s2", "Edit Calculator B", ["code/Calculator.cs"], [], AssignedAgentKey: "ino.slice-2"),
        };

        var rule = new NoOverlappingFileSlices(overlappingSameWave);
        Assert.Equal("overlapping_file_slices", rule.Name);
        Assert.True(rule.Broken);
        Assert.Contains("s1", rule.Message, StringComparison.Ordinal);
        Assert.Contains("s2", rule.Message, StringComparison.Ordinal);

        // Directory prefix overlap in same wave is also caught!
        var prefixOverlap = new[]
        {
            new EngineerTaskSlice("s-dir", "Own directory", ["code/math"], []),
            new EngineerTaskSlice("s-file", "Own nested file", ["code/math/Adder.cs"], []),
        };
        Assert.True(new NoOverlappingFileSlices(prefixOverlap).Broken);

        // Sequential dependency across Wave 0 -> Wave 1 on the same file is valid!
        var sequentialWaves = new[]
        {
            new EngineerTaskSlice("w0", "Foundation", ["code/Calculator.cs"], []),
            new EngineerTaskSlice("w1", "Refinement", ["code/Calculator.cs"], ["w0"]),
        };
        var seqRule = new NoOverlappingFileSlices(sequentialWaves);
        Assert.False(seqRule.Broken);
        var waves = EngineerTaskSlices.ComputeWaves(sequentialWaves);
        Assert.Equal(2, waves.Length);
        // The workbench refuses such a plan from the specialist: EngineerSpecialistRunFacts.ThePlanTheSpecialistDraftsIsRefusedWhenTwoSlicesOwnOneFile.
    }

    [Fact]
    public async Task ExternalCliHarnessMapsClaudeAndCodexArgumentsSyncsWorktreeIncludeAndStreamsProgress()
    {
        var sourceRepo = Path.Combine(_root, "cli-src-repo");
        var wtDir = Path.Combine(_root, "cli-wt-dir");
        Directory.CreateDirectory(Path.Combine(sourceRepo, "config"));
        Directory.CreateDirectory(Path.Combine(wtDir, "code"));

        await File.WriteAllTextAsync(Path.Combine(sourceRepo, ".worktreeinclude"), "# copy local dev config\nconfig/local.settings.txt\n", Ct);
        await File.WriteAllTextAsync(Path.Combine(sourceRepo, "config", "local.settings.txt"), "MODE=test\n", Ct);
        await File.WriteAllTextAsync(Path.Combine(wtDir, "code", "Calculator.cs"), "namespace Demo;\npublic static class Calculator { public static int Add(int a, int b) => a + b; }\n", Ct);

        var fakeCli = MutatingCli();

        var claude = new ExternalCliHarness(EngineeringHarnessKind.ClaudeCli, confinedRunner: fakeCli);
        var codex = new ExternalCliHarness(EngineeringHarnessKind.CodexCli, confinedRunner: fakeCli);

        Assert.Equal(["-p", "Fix bug", "--output-format", "stream-json", "--verbose"], claude.BuildCliArguments("Fix bug"));
        Assert.Equal(["exec", "--json", "Fix bug"], codex.BuildCliArguments("Fix bug"));
        _ = await claude.IsAvailableAsync(Ct);

        var claudeProgress = new List<OperationProgressed>();
        var req = new EngineeringHarnessRequest(
            FlowId: "owner/flow.engineer/cli1",
            RunId: "cli1",
            RepositoryId: "os",
            Goal: "Add Subtract via CLI benchmark",
            WorktreeId: "wt-0",
            WorktreePath: wtDir,
            InstanceIndex: 0,
            TotalInstances: 1,
            Strategy: "surgical-patch",
            StrategyLabel: "Minimal Surgical Patch",
            StrategyPromptLens: "Minimal diff.",
            Harness: EngineeringHarnessKind.ClaudeCli,
            RatifiedPlan: new RatifiedPlan("Add Subtract via CLI benchmark", "CLI adapter", [], []),
            SourceRepositoryPath: sourceRepo);

        var res = await claude.ExecuteAsync(req, sig =>
        {
            claudeProgress.Add(sig);
            return Task.CompletedTask;
        }, Ct);

        Assert.True(res.Succeeded, res.FailureDetail);
        Assert.True(File.Exists(Path.Combine(wtDir, "config", "local.settings.txt")));
        Assert.Contains("code/Calculator.cs", res.TouchedFiles);
        Assert.Equal("Applied Subtract via stream-json.", res.Summary);
        Assert.Equal([0, 25, 60, 100], claudeProgress.Select(static p => p.Percent).ToArray());
        var spec = Assert.Single(fakeCli.Specs);
        Assert.Equal("claude", Path.GetFileNameWithoutExtension(spec.ExecutablePath));
        Assert.Contains("stream-json", spec.Arguments);
        Assert.Equal(NetworkPolicy.PublicInternetOnly, spec.Network);
        Assert.Equal(Path.GetFullPath(wtDir), spec.WorkingDirectory);
    }

    [Fact]
    public async Task EngineerPlannerHydratesRoslynCodeGraphAndWorkingMemoryBriefIntoDisjointRatifiedPlanSlices()
    {
        var (_, checkout, home) = CreateBareOriginAndCheckout("planner-codegraph");
        await File.WriteAllTextAsync(
            Path.Combine(checkout, "code", "Vector2Int.cs"),
            """
            namespace Demo;

            public readonly record struct Vector2Int(int X, int Y);
            """,
            Ct);
        await File.WriteAllTextAsync(
            Path.Combine(checkout, "code", "LegacyObsoleteMath.cs"),
            """
            namespace Demo;

            public static class LegacyObsoleteMath
            {
                public static int Obsolete() => -1;
            }
            """,
            Ct);
        await File.WriteAllTextAsync(
            Path.Combine(checkout, "code", "DuplicateCalculatorMirror.cs"),
            """
            namespace DemoMirror;

            public static class Calculator
            {
                public static int Add(int a, int b) => a + b;
            }
            """,
            Ct);

        var workTree = new WorkTreeService(options: new WorkTreeOptions
        {
            HomeDirectory = home,
            VerifyFormatting = false,
        });
        workTree.RegisterRepository(new RegisteredRepository("os", checkout, DefaultBaseBranch: "main"));

        var roslyn = new WorktreeRoslynAnalyzer();
        var repoBriefMemory = new RepoBriefWorkingMemory(
            "repo:os",
            "Delete LegacyObsoleteMath.cs and keep Calculator and Vector2Int pure value helpers.");

        // Part 1: Deterministic synthesis (without IModelInference) embeds <= 2 KB CodeGraphDigest, grounded CleanupTargets, and disjoint Wave-0 slices!
        await using var deterministicSp = new ServiceCollection()
            .AddSingleton<IWorkTree>(workTree)
            .AddSingleton<IWorktreeRoslyn>(roslyn)
            .AddSingleton<IWorkingMemory>(repoBriefMemory)
            .BuildServiceProvider();

        var deterministicPlanner = new EngineerPlanner(deterministicSp);
        var deterministicPlan = await deterministicPlanner.PlanAsync(
            "os",
            "Delete LegacyObsoleteMath and add Subtract to Calculator plus Dot to Vector2Int",
            [".cs"],
            maxChangedFiles: 5,
            Ct);

        Assert.Null(deterministicPlan.Validate(5));
        Assert.False(string.IsNullOrWhiteSpace(deterministicPlan.CodeGraphDigest));
        Assert.True(Encoding.UTF8.GetByteCount(deterministicPlan.CodeGraphDigest!) <= RepositoryCodeGraphDigest.MaxBytes);
        Assert.Contains("BRIEF[repo:os]: Delete LegacyObsoleteMath.cs", deterministicPlan.CodeGraphDigest!, StringComparison.Ordinal);
        Assert.Contains("CLEANUP_CANDIDATES:", deterministicPlan.CodeGraphDigest!, StringComparison.Ordinal);
        Assert.Contains("DUPLICATE_SYMBOLS: Calculator", deterministicPlan.CodeGraphDigest!, StringComparison.Ordinal);
        Assert.Contains("code/Calculator.cs", deterministicPlan.CodeGraphDigest!, StringComparison.Ordinal);
        Assert.Contains("code/Vector2Int.cs", deterministicPlan.CodeGraphDigest!, StringComparison.Ordinal);

        var ratified = deterministicPlan.ToRatifiedPlan();
        Assert.Contains("code/LegacyObsoleteMath.cs", ratified.CleanupTargets);
        Assert.False(ratified.DisjointSlicesRule().Broken, ratified.DisjointSlicesRule().Message);
        Assert.Contains(ratified.Slices, static s => s.OwnedPaths.Contains("code/Calculator.cs", StringComparer.OrdinalIgnoreCase));
        Assert.Contains(ratified.Slices, static s => s.OwnedPaths.Contains("code/Vector2Int.cs", StringComparer.OrdinalIgnoreCase));
        Assert.Single(ratified.TopologicalWaves());
        Assert.True(ratified.TopologicalWaves()[0].Length >= 2);

        // Part 2: Multi-agent Architect + Critic prompts receive the compact <= 2 KB RepositoryCodeGraphDigest and normalize overlapping slices!
        var seenPrompts = new List<string>();
        var turns = new Queue<Func<InferenceRequest, AiMessage>>(
        [
            req =>
            {
                var prompt = string.Join("\n", req.Messages.SelectMany(static m => m.Content.OfType<AiText>()).Select(static t => t.Text));
                seenPrompts.Add(prompt);
                return new AiMessage("assistant",
                [
                    new AiText("""
                        {
                          "goal": "Delete LegacyObsoleteMath and update Calculator & Vector2Int",
                          "architectureSummary": "Grounded CodeGraph plan across Calculator.cs and Vector2Int.cs.",
                          "cleanupTargets": ["code/LegacyObsoleteMath.cs"],
                          "tasks": [
                            { "id": "s-calc", "title": "Add Subtract", "language": "csharp", "targetFiles": ["code/Calculator.cs"], "dependsOn": [], "instructions": "Add Subtract" },
                            { "id": "s-vec", "title": "Add Dot", "language": "csharp", "targetFiles": ["code/Vector2Int.cs"], "dependsOn": [], "instructions": "Add Dot" }
                          ]
                        }
                        """),
                ]);
            },
            req =>
            {
                var prompt = string.Join("\n", req.Messages.SelectMany(static m => m.Content.OfType<AiText>()).Select(static t => t.Text));
                seenPrompts.Add(prompt);
                return new AiMessage("assistant",
                [
                    new AiText("""
                        {
                          "goal": "Delete LegacyObsoleteMath and update Calculator & Vector2Int",
                          "architectureSummary": "Grounded CodeGraph plan with disjoint Wave-0 slices.",
                          "criticReview": "Verified NoOverlappingFileSlices and LegacyObsoleteMath cleanup.",
                          "cleanupTargets": ["code/LegacyObsoleteMath.cs"],
                          "tasks": [
                            { "id": "s-calc", "title": "Add Subtract", "language": "csharp", "targetFiles": ["code/Calculator.cs"], "dependsOn": [], "instructions": "Add Subtract" },
                            { "id": "s-vec", "title": "Add Dot", "language": "csharp", "targetFiles": ["code/Vector2Int.cs"], "dependsOn": [], "instructions": "Add Dot" }
                          ],
                          "slices": [
                            { "sliceId": "s-calc", "title": "Add Subtract", "ownedPaths": ["code/Calculator.cs"], "dependsOnSliceIds": [], "assignedAgentKey": "ino.slice-1", "language": "csharp", "instructions": "Add Subtract" },
                            { "sliceId": "s-vec", "title": "Add Dot", "ownedPaths": ["code/Vector2Int.cs"], "dependsOnSliceIds": [], "assignedAgentKey": "ino.slice-2", "language": "csharp", "instructions": "Add Dot" }
                          ]
                        }
                        """),
                ]);
            },
        ]);

        await using var llmSp = new ServiceCollection()
            .AddSingleton<IWorkTree>(workTree)
            .AddSingleton<IWorktreeRoslyn>(roslyn)
            .AddSingleton<IWorkingMemory>(repoBriefMemory)
            .AddSingleton<IModelInference>(new QueueInference(turns))
            .AddSingleton<IModelRoleClients, ModelRoleClients>()
            .BuildServiceProvider();

        var llmPlanner = new EngineerPlanner(llmSp);
        var llmPlan = await llmPlanner.PlanAsync("os", "Delete LegacyObsoleteMath and update Calculator & Vector2Int", [".cs"], 5, Ct);

        Assert.Equal(2, seenPrompts.Count);
        Assert.All(seenPrompts, static p =>
        {
            Assert.Contains("[Repository CodeGraphDigest (<=2KB)]", p, StringComparison.Ordinal);
            Assert.Contains("BRIEF[repo:os]:", p, StringComparison.Ordinal);
            Assert.Contains("CODEGRAPH_OUTLINES:", p, StringComparison.Ordinal);
        });

        var llmRatified = llmPlan.ToRatifiedPlan();
        Assert.Equal(["code/LegacyObsoleteMath.cs"], llmRatified.CleanupTargets);
        Assert.False(llmRatified.DisjointSlicesRule().Broken);
        Assert.Equal(2, llmRatified.Slices.Length);
    }

    [Fact]
    public async Task EngineerLiveVerifierValidatesLiveAggregateScreenViewsPlaywrightProbesAndCatchesBrokenUiState()
    {
        var treeDir = Path.Combine(_root, "live-ui-gate-wt");
        Directory.CreateDirectory(treeDir);
        var srcRoot = "s" + "rc";
        string[] uiTouchedFiles =
        [
            $"{srcRoot}/IntoChat.OS.Apps/Tasks/TasksApp.cs",
            "ui/lib/desktop/live_desktop_shell.dart",
        ];

        Assert.True(EngineerLiveVerifier.TouchesUiSurface(uiTouchedFiles));
        Assert.False(EngineerLiveVerifier.TouchesUiSurface([$"{srcRoot}/Modules/Catalog/Flows/EngineerFlow.cs"]));

        // Host the real TasksApp AggregateScreen on TestOS to verify valid live View tree + AppShellNode + AutomationName invariants!
        await using var os = TestOS.Local();
        var brain = new BrainId("owner");
        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", brain));
        os.RegisterCatalog();
        os.Register(typeof(UiModule).Assembly);
        os.Register(typeof(IntoChat.OS.Apps.Tasks.TasksApp).Assembly);

        var liveTasksScreen = os.Get<IScreen>(new NeuronId(brain, "app.tasks", "default"));
        var openedTasksView = await liveTasksScreen.Open();
        Assert.NotNull(openedTasksView);

        var healthyConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["IntoChatOS:Engineer:LiveBaseUrl"] = "http://127.0.0.1:19876",
            })
            .Build();
        var healthyHttpFactory = new StubHttpClientFactory(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"status\":\"Healthy\"}", Encoding.UTF8, "application/json"),
        });
        var healthyPageSession = new FakeBrowserPageSession(
            connected: true,
            new BrowserObservation("http://127.0.0.1:19876/tasks", "IntoChat Tasks", "Tasks shell ready", []));

        await using var healthySp = new ServiceCollection()
            .AddSingleton<IConfiguration>(healthyConfig)
            .AddSingleton<IHttpClientFactory>(healthyHttpFactory)
            .AddSingleton<IBrowserPageSession>(healthyPageSession)
            .BuildServiceProvider();

        using var healthyVerifier = new EngineerLiveVerifier(services: healthySp);
        var passingReport = await healthyVerifier.VerifyLiveAsync(new LiveVerificationRequest(treeDir, "Verify valid AggregateScreen view, Playwright DOM session, and loopback health", uiTouchedFiles, TraceId: "trace-ui-ok", TraceReader: null, Screens: [("app.tasks", liveTasksScreen)]), Ct);

        Assert.True(passingReport.Succeeded, passingReport.Summary);
        Assert.True(passingReport.HostHealthy);
        Assert.True(passingReport.McpProbesPassed);
        Assert.True(passingReport.PlaywrightPassed);
        Assert.Equal(0, passingReport.Http4xxCount);
        Assert.Equal(0, passingReport.Http5xxCount);
        Assert.Equal(0, passingReport.ErrorSpanCount);
        Assert.Contains(passingReport.Probes, static p => p.Name == "ui-view-tree-gate" && p.Passed);
        Assert.Contains(passingReport.Probes, static p => p.Name == "ui-loopback-http-gate" && p.Passed);
        Assert.Contains(passingReport.Probes, static p => p.Name == "playwright-page-session" && p.Passed);

        var passingScore = EngineerCandidateScore.Compute(
            new string('a', 40),
            "--- a/ui/lib/src/nodes/app_shell.dart\n+++ b/ui/lib/src/nodes/app_shell.dart\n@@ -1 +1 @@\n-// old\n+// new\n",
            changedLines: 2,
            new EngineerBuildReport(true, true, true, true, 10, 0, 0, 0, [], 50, "OK"),
            passingReport);
        Assert.True(passingScore.LiveVerifyPassed);
        Assert.True(passingScore.AllGatesPassed);

        // Broken UI Case 1: Broken AppShellNode layout (empty key/automationName & empty Column body) + duplicate button keys!
        var brokenShellJson = JsonDocument.Parse(
            """
            {
              "title": "Broken Studio",
              "root": {
                "kind": "appShell",
                "key": "",
                "automationName": "",
                "body": { "kind": "column", "children": [] },
                "toolbar": {
                  "kind": "row",
                  "children": [
                    { "kind": "button", "key": "dup-btn", "label": "One", "automationName": "One" },
                    { "kind": "button", "key": "dup-btn", "label": "Two", "automationName": "" }
                  ]
                }
              }
            }
            """).RootElement.Clone();
        var brokenShellScreen = new FakeVerifyScreen(brokenShellJson);

        var brokenShellReport = await healthyVerifier.VerifyLiveAsync(new LiveVerificationRequest(treeDir, "Detect broken AppShellNode and missing AutomationName/duplicate key invariants", uiTouchedFiles, TraceId: "trace-ui-broken-shell", TraceReader: null, Screens: [("app.engineer", brokenShellScreen)]), Ct);

        Assert.False(brokenShellReport.Succeeded);
        Assert.False(brokenShellReport.McpProbesPassed);
        Assert.False(brokenShellReport.PlaywrightPassed);
        Assert.Contains(brokenShellReport.Probes, static p => p.Name == "ui-view-tree-gate" && !p.Passed);
        var failedScreenProbe = Assert.Single(brokenShellReport.Probes, static p => p.Name == "mcp-screen-app.engineer");
        Assert.False(failedScreenProbe.Passed);
        Assert.Contains("AppShellNode", failedScreenProbe.Detail, StringComparison.Ordinal);
        Assert.Contains("dup-btn", failedScreenProbe.Detail, StringComparison.Ordinal);

        // Broken UI Case 2: HTTP 503 loopback failure prevents LiveVerifyPassed = true!
        var failingHttpFactory = new StubHttpClientFactory(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        await using var failingHttpSp = new ServiceCollection()
            .AddSingleton<IConfiguration>(healthyConfig)
            .AddSingleton<IHttpClientFactory>(failingHttpFactory)
            .BuildServiceProvider();
        using var failingHttpVerifier = new EngineerLiveVerifier(services: failingHttpSp);

        var http503Report = await failingHttpVerifier.VerifyLiveAsync(new LiveVerificationRequest(treeDir, "Detect HTTP 503 loopback failure", uiTouchedFiles, TraceId: "trace-ui-503", TraceReader: null, Screens: [("app.tasks", liveTasksScreen)]), Ct);

        Assert.False(http503Report.Succeeded);
        Assert.True(http503Report.Http5xxCount >= 1);
        var failingScore = EngineerCandidateScore.Compute(
            new string('b', 40),
            "+// change\n",
            changedLines: 1,
            new EngineerBuildReport(true, true, true, true, 10, 0, 0, 0, [], 50, "OK"),
            http503Report);
        Assert.False(failingScore.LiveVerifyPassed);
        Assert.False(failingScore.ZeroTelemetryErrors);
    }

    [Fact]
    public void BuildVerifier_ParsesTrxCountsAndFailingTestNames()
    {
        const string trxXml = """
            <?xml version="1.0" encoding="utf-8"?>
            <TestRun id="6bfebc1f-930e-4796-b65c-d5e9a13b1e48" name="agent@host" xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
              <Results>
                <UnitTestResult testName="Demo.CalculatorFacts.Add_ReturnsSum" outcome="Passed" duration="00:00:00.0100000" />
                <UnitTestResult testName="Demo.CalculatorFacts.Divide_ByZero_Throws" outcome="Failed" duration="00:00:00.0250000">
                  <Output>
                    <ErrorInfo>
                      <Message>Assert.Throws() Failure: Expected typeof(DivideByZeroException) but no exception was thrown.</Message>
                      <StackTrace>at Demo.CalculatorFacts.Divide_ByZero_Throws() in CalculatorFacts.cs:line 42</StackTrace>
                    </ErrorInfo>
                  </Output>
                </UnitTestResult>
                <UnitTestResult testName="Demo.CalculatorFacts.Multiply_LargeNumbers" outcome="Passed" duration="00:00:00.0050000" />
                <UnitTestResult testName="Demo.CalculatorFacts.FutureFeature_Skipped" outcome="NotExecuted" duration="00:00:00.0000000" />
              </Results>
              <ResultSummary outcome="Failed">
                <Counters total="4" executed="3" passed="2" failed="1" error="0" timeout="0" aborted="0" inconclusive="0" notExecuted="1" />
              </ResultSummary>
            </TestRun>
            """;

        var parsed = EngineerBuildVerifier.ParseTrxXml(trxXml);

        Assert.Equal(2, parsed.Passed);
        Assert.Equal(1, parsed.Failed);
        Assert.Equal(1, parsed.Skipped);
        var diagnostic = Assert.Single(parsed.Diagnostics);
        Assert.Contains("Demo.CalculatorFacts.Divide_ByZero_Throws", diagnostic, StringComparison.Ordinal);
        Assert.Contains("DivideByZeroException", diagnostic, StringComparison.Ordinal);

        var trxPath = Path.Combine(_root, "sample-results.trx");
        File.WriteAllText(trxPath, trxXml, Encoding.UTF8);
        var fromFile = EngineerBuildVerifier.ParseTrxFile(trxPath);
        Assert.Equal(2, fromFile.Passed);
        Assert.Equal(1, fromFile.Failed);
        Assert.Equal(1, fromFile.Skipped);
        Assert.Single(fromFile.Diagnostics);
    }

    private sealed class FakeTraceReader(TraceEntry[] entries) : ITraceReader
    {
        public Task<TracePage> ReadTrace(string traceId, long since, int limit)
            => Task.FromResult(new TracePage(entries));
    }

    private sealed class FakeVerifyScreen(JsonElement view) : IScreen
    {
        public Task<PublishedView?> Open() => Read();

        public Task<PublishedView?> Read(string? alias = null)
            => Task.FromResult<PublishedView?>(new PublishedView(alias ?? "app.engineer", 1, view));

        public Task Request(string signal, JsonElement? args = null) => Task.CompletedTask;

        public Task Dispatch(DigitalBrain.UI.Command command) => Task.CompletedTask;

        public Task<PublishedView?> ReadChild(string path) => Task.FromResult<PublishedView?>(null);
    }

    private sealed class QueueInference(Queue<Func<InferenceRequest, AiMessage>> turns) : IModelInference
    {
        public bool HasProfile(string name) => true;

        public Task<ModelDescriptor> Describe(ModelSelection? selection, ModelId? model, CancellationToken cancellationToken, string? brainId)
            => Task.FromResult(new ModelDescriptor("Ollama", "qwen2.5-coder:14b", "default", "local", CapabilitySupport.Supported, CapabilitySupport.Unsupported, CapabilitySupport.Supported));

        public Task<InferenceResult> Generate(InferenceRequest request, ModelId? model, CancellationToken cancellationToken, string? brainId)
            => Task.FromResult(new InferenceResult([turns.Dequeue()(request)], "stop", null, null, "qwen2.5-coder:14b"));

        public IAsyncEnumerable<InferenceUpdate> GenerateStreaming(InferenceRequest request, ModelId? model, CancellationToken cancellationToken, string? brainId)
            => throw new NotSupportedException();
    }

    private static ScriptedConfinedRunner MutatingCli()
        => new(async (spec, ct) =>
        {
            await File.WriteAllTextAsync(
                Path.Combine(spec.WorkingDirectory, "code", "Calculator.cs"),
                "namespace Demo;\npublic static class Calculator { public static int Add(int a, int b) => a + b; public static int Subtract(int a, int b) => a - b; }\n",
                ct);

            return ScriptedConfinedRunner.Result(standardOutput: """
                {"type":"progress","message":"Inspecting worktree"}
                {"type":"result","result":"Applied Subtract via stream-json."}
                """);
        });

    private sealed class RepoBriefWorkingMemory(string briefKey, string briefContent) : IWorkingMemory
    {
        public Task<WorkingMemorySnapshot> Read() => Task.FromResult(new WorkingMemorySnapshot());

        public Task<WorkingMemoryStartupPack> ReadStartupPack()
            => Task.FromResult(new WorkingMemoryStartupPack
            {
                Revision = 1,
                Project = "IntoChat OS Repository",
                AvailableBriefs = [new ContextBriefSummary(briefKey, "Repository Brief", "project", briefContent.Length, DateTimeOffset.UtcNow)],
            });

        public Task<WorkingMemoryStartupPack> FreezeSession(string sessionId) => ReadStartupPack();

        public Task<WorkingMemoryScratchpad> UpsertScratchpad(WorkingMemorySection section, string entry, string? replaceMatching = null)
            => Task.FromResult(new WorkingMemoryScratchpad());

        public Task<WorkingMemoryScratchpad> RemoveScratchpad(WorkingMemorySection section, string match)
            => Task.FromResult(new WorkingMemoryScratchpad());

        public Task<WorkingMemoryScratchpad> SetScratchpad(WorkingMemoryScratchpad scratchpad)
            => Task.FromResult(scratchpad);

        public Task<WorkingMemorySlice> SetSlice(WorkingMemorySliceKind kind, string content)
            => Task.FromResult(new WorkingMemorySlice(kind, content, DateTimeOffset.UtcNow));

        public Task<WorkingMemorySlice?> GetSlice(WorkingMemorySliceKind kind)
            => Task.FromResult<WorkingMemorySlice?>(null);

        public Task<ContextBriefSummary> PutBrief(string key, string title, string category, string content)
            => Task.FromResult(new ContextBriefSummary(key, title, category, content.Length, DateTimeOffset.UtcNow));

        public Task<bool> RemoveBrief(string key) => Task.FromResult(true);

        public Task<ContextBrief?> GetBrief(string key)
            => Task.FromResult<ContextBrief?>(string.Equals(key, briefKey, StringComparison.OrdinalIgnoreCase)
                ? new ContextBrief(briefKey, "Repository Brief", "project", briefContent, DateTimeOffset.UtcNow)
                : null);

        public Task<ContextBriefSummary[]> ListBriefs(string? category = null)
            => Task.FromResult<ContextBriefSummary[]>([new ContextBriefSummary(briefKey, "Repository Brief", "project", briefContent.Length, DateTimeOffset.UtcNow)]);
    }

    private sealed class StubHttpClientFactory(Func<HttpRequestMessage, HttpResponseMessage> responder) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
            => new(new DelegatingStubHandler(responder));

        private sealed class DelegatingStubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
                => Task.FromResult(responder(request));
        }
    }

    private sealed class FakeBrowserPageSession(bool connected, BrowserObservation observation) : IBrowserPageSession
    {
        public bool Connected => connected;

        public string? Url => observation.Url;

        public string? Title => observation.Title;

        public Task<BrowserObservation> NavigateAsync(string url, CancellationToken ct) => Task.FromResult(observation);

        public Task<BrowserObservation> SnapshotAsync(CancellationToken ct) => Task.FromResult(observation);

        public Task<BrowserObservation> ClickAsync(string selector, CancellationToken ct) => Task.FromResult(observation);

        public Task<BrowserObservation> FillAsync(string selector, string value, CancellationToken ct) => Task.FromResult(observation);

        public Task<string> EvaluateAsync(string expression, CancellationToken ct) => Task.FromResult("{}");

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static string RunGit(string workingDirectory, IReadOnlyList<string> args)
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
}
