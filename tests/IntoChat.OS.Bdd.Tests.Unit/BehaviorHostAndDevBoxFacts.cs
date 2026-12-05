using System.Diagnostics;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Microsoft.GitHub;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Modules.Workspace.DevBox;
using IntoChat.OS.Tests.Support.Fakes;
using IntoChat.OS.Tests.Support.Fakes.GitHub;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Bdd.Tests.Unit;

public sealed class BehaviorHostAndDevBoxFacts
{
    private static readonly BrainId OwnerBrain = new("owner");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task BehaviorHost_MountsTopLevelGitHubPreReviewScriptUnder100Ms_ReactsToSignal_AndHotReloadsInPlace()
    {
        const string scriptId = "github-issue-prereview";
        const string v1Source = """
            using IntoChat.OS.Modules.Microsoft.GitHub;
            using IntoChat.OS.Modules.Microsoft.GitHub.Signals;

            await foreach (var ev in Brain.On<GitHubIssueOpened>(ct: ct))
            {
                var opened = ev.Signal;
                var issue = Brain.Get<IGitHubIssue>(GitHubIssueKey.Of(opened.Repository, opened.Number));
                await issue.Comment($"Pre-review v1: checked #{opened.Number} ({opened.Title}).", ct);
            }
            """;

        const string v2Source = """
            using IntoChat.OS.Modules.Microsoft.GitHub;
            using IntoChat.OS.Modules.Microsoft.GitHub.Signals;

            await foreach (var ev in Brain.On<GitHubIssueOpened>(ct: ct))
            {
                var opened = ev.Signal;
                var issue = Brain.Get<IGitHubIssue>(GitHubIssueKey.Of(opened.Repository, opened.Number));
                await issue.Comment($"Pre-review v2: re-checked #{opened.Number} ({opened.Title}).", ct);
            }
            """;

        await using var os = CreateBehaviorTestOs();
        var issue101 = SeedGitHubIssue(os, "intochat/demo", 101, "First behavior issue", "Initial body", seedRepoConnection: true);
        var issue102 = SeedGitHubIssue(os, "intochat/demo", 102, "Second behavior issue", "Hot reload body", seedRepoConnection: false);

        using var owner = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));
        var host = os.Brain.Get<IBehaviorHost>();

        // Warm Roslyn metadata/JIT via InspectCapabilities and verify extracted capabilities before timed Mount.
        var capabilities = await host.InspectCapabilities(scriptId, v1Source, Ct);
        Assert.True(capabilities.IsValid, string.Join("; ", capabilities.ValidationErrors));
        Assert.Contains("github.issue", capabilities.ScopedContracts);
        Assert.Contains("github.issue.opened", capabilities.SubscribedSignals);

        var sw = Stopwatch.StartNew();
        var mountV1 = await host.Mount(scriptId, v1Source, capabilities.Sha256, ct: Ct);
        sw.Stop();

        Assert.True(mountV1.Succeeded, string.Join("; ", mountV1.Errors));
        Assert.True(sw.ElapsedMilliseconds < 100, $"Expected hot mount < 100ms, actual was {sw.ElapsedMilliseconds}ms.");
        Assert.NotNull(mountV1.Manifest);

        await OpenGitHubIssueInboundAsync(os, issue101, "evt-prereview-101");
        await WaitForCommentAsync(os, issue101, "Pre-review v1: checked #101 (First behavior issue).");

        // Hot-reload updated source onto the same scriptId with zero host restart.
        var capsV2 = await host.InspectCapabilities(scriptId, v2Source, Ct);
        Assert.True(capsV2.IsValid, string.Join("; ", capsV2.ValidationErrors));

        var mountV2 = await host.Mount(scriptId, v2Source, capsV2.Sha256, ct: Ct);
        Assert.True(mountV2.Succeeded, string.Join("; ", mountV2.Errors));

        var mounted = await host.ListMounted(Ct);
        var active = Assert.Single(mounted, m => m.ScriptId == scriptId);
        Assert.Equal(capsV2.Sha256, active.Sha256);

        await OpenGitHubIssueInboundAsync(os, issue102, "evt-prereview-102");
        await WaitForCommentAsync(os, issue102, "Pre-review v2: re-checked #102 (Second behavior issue).");

        var state102 = await os.Brain.Get<IGitHubIssue>(issue102).State(Ct);
        Assert.DoesNotContain(state102.Comments, c => c.Body.Contains("Pre-review v1:", StringComparison.Ordinal));
        Assert.Single(state102.Comments, c => c.Body.Contains("Pre-review v2:", StringComparison.Ordinal));

        Assert.True(await host.Unmount(scriptId, Ct));
    }

    [Fact]
    public async Task BehaviorHost_FailsClosedOnApprovalDigestMismatch_AndOnUndeclaredContractCall()
    {
        const string undeclaredContractSource = """
            using IntoChat.OS.Modules.Microsoft.GitHub;
            using IntoChat.OS.Modules.Microsoft.GitHub.Signals;

            static T HiddenResolve<T>(DigitalBrain.IBrain b, string key) where T : class => b.Get<T>(key);

            await foreach (var ev in Brain.On<GitHubIssueOpened>(ct: ct))
            {
                var opened = ev.Signal;
                _ = Brain.Get<IGitHubIssue>(GitHubIssueKey.Of(opened.Repository, opened.Number));
                var pr = HiddenResolve<IGitHubPullRequest>(Brain, GitHubPullRequestKey.Of(opened.Repository, opened.Number));
                _ = await pr.State(ct);
            }
            """;

        await using var os = CreateBehaviorTestOs();
        var issueKey = SeedGitHubIssue(os, "intochat/demo", 202, "Fence check", "Verify scoped contract fence");

        using var owner = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));
        var host = os.Brain.Get<IBehaviorHost>();

        var caps = await host.InspectCapabilities("fence-test", undeclaredContractSource, Ct);
        Assert.True(caps.IsValid, string.Join("; ", caps.ValidationErrors));
        Assert.Equal(["github.issue"], caps.ScopedContracts);

        // 1. Mismatched approvedSha256 fails closed at Mount time.
        var badDigest = await host.Mount("fence-test", undeclaredContractSource, new string('0', 64), ct: Ct);
        Assert.False(badDigest.Succeeded);
        Assert.Contains(badDigest.Errors, e => e.Contains("Approval digest mismatch", StringComparison.Ordinal));
        Assert.Empty(await host.ListMounted(Ct));

        // 2. Calling undeclared IGitHubPullRequest at runtime fails closed on MountedBehaviorBrain.
        var mounted = await host.Mount("fence-test", undeclaredContractSource, caps.Sha256, ct: Ct);
        Assert.True(mounted.Succeeded, string.Join("; ", mounted.Errors));

        await OpenGitHubIssueInboundAsync(os, issueKey, "evt-fence-202");

        var faulted = await WaitForFaultedManifestAsync(host, "fence-test");
        Assert.Equal(BehaviorMountStatus.Faulted, faulted.Status);
        Assert.NotNull(faulted.LastError);
        Assert.Contains("IGitHubPullRequest", faulted.LastError, StringComparison.Ordinal);
        Assert.Contains("ScopedContracts", faulted.LastError, StringComparison.Ordinal);

        Assert.True(await host.Unmount("fence-test", Ct));
    }

    [Fact]
    public async Task DevBox_ReturnsSemanticRoslynDiagnostics_EnforcesPathConfinement_AndRefusesAgentGitPush()
    {
        var tempWorkspace = Path.Combine(Path.GetTempPath(), "intochat-devbox-bdd-" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(tempWorkspace);
        try
        {
            await using var os = CreateDevBoxTestOs();
            using (os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain)))
            {
                var devBox = os.Brain.DevBox();
                var ready = await devBox.EnsureReady(
                    new DevBoxSpec(PreferredPlacement: DevBoxPlacementKind.LocalDirect, WorkspaceRoot: tempWorkspace),
                    Ct);
                Assert.Equal(DevBoxLifecycleState.Ready, ready.Lifecycle);
                Assert.Equal(DevBoxPlacementKind.LocalDirect, ready.Placement.Kind);

                await devBox.GitInit("main", Ct);

                const string csproj = """
                    <Project Sdk="Microsoft.NET.Sdk">
                      <PropertyGroup>
                        <TargetFramework>net11.0</TargetFramework>
                        <ImplicitUsings>enable</ImplicitUsings>
                        <Nullable>enable</Nullable>
                      </PropertyGroup>
                    </Project>
                    """;

                const string brokenCSharp = """
                    namespace SampleLib;

                    public static class CalculatorSample
                    {
                        public static int Compute(int x) => x + undeclaredIdentifier;
                    }
                    """;

                await devBox.WriteFile("SampleLib.csproj", csproj, ct: Ct);
                await devBox.WriteFile("CalculatorSample.cs", brokenCSharp, ct: Ct);

                var roslyn = os.Brain.DevBoxRoslyn();
                var brokenDiagnostics = await roslyn.Diagnostics(ct: Ct);
                Assert.Contains(
                    brokenDiagnostics,
                    d => d.Id == "CS0103" && d.Severity == "Error" && d.IsSemantic && d.RelativePath == "CalculatorSample.cs");

                const string fixedCSharp = """
                    namespace SampleLib;

                    public static class CalculatorSample
                    {
                        public static int Compute(int x) => x + 42;
                    }
                    """;

                await devBox.WriteFile("CalculatorSample.cs", fixedCSharp, ct: Ct);
                var cleanDiagnostics = await roslyn.Diagnostics(ct: Ct);
                Assert.DoesNotContain(cleanDiagnostics, d => d.Severity == "Error");

                var commitSha = await devBox.GitCommit("Add CalculatorSample", ct: Ct);
                Assert.False(string.IsNullOrWhiteSpace(commitSha));

                // Path traversal escape fails closed.
                var escapeError = await Assert.ThrowsAsync<InvalidOperationException>(
                    () => devBox.WriteFile("../../etc/passwd", "blocked", ct: Ct));
                Assert.Contains("Path gate rejected", escapeError.Message, StringComparison.OrdinalIgnoreCase);

                // [PersonOnly] GitPush fails closed when invoked by an Agent caller.
                using (os.Edge.Enter(os.Edge.Agent(new Actor.Person("owner", "owner"), OwnerBrain)))
                {
                    await Assert.ThrowsAsync<UnauthorizedAccessException>(
                        () => devBox.GitPush("main", commitSha, ct: Ct));
                }
            }
        }
        finally
        {
            if (Directory.Exists(tempWorkspace))
            {
                try
                {
                    Directory.Delete(tempWorkspace, recursive: true);
                }
                catch
                {
                    // Best-effort cleanup of temp git directory.
                }
            }
        }
    }

    private static TestOS CreateBehaviorTestOs()
    {
        var config = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();
        AppsModule.ConfigureServices(services, config);
        RoslynModule.ConfigureServices(services, config);
        services.RemoveAll<ISecretRedactor>();
        services.AddSingleton<ISecretRedactor>(PassThroughSecretRedactor.Instance);
        new FakeSet().GitHub().Apply(services);
        var provider = services.BuildServiceProvider();

        var os = TestOS.Local(options =>
        {
            options.DefaultBrain = OwnerBrain;
            options.Services = provider;
        });
        os.Register(typeof(AppsModule).Assembly);
        os.Register(typeof(GitHubModule).Assembly);
        return os;
    }

    private static TestOS CreateDevBoxTestOs()
    {
        var config = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();
        DevBoxModule.ConfigureServices(services, config);
        RoslynModule.ConfigureServices(services, config);
        var provider = services.BuildServiceProvider();

        var os = TestOS.Local(options =>
        {
            options.DefaultBrain = OwnerBrain;
            options.Services = provider;
        });
        os.Register(typeof(DevBoxModule).Assembly);
        return os;
    }

    private static string SeedGitHubIssue(TestOS os, string slug, int number, string title, string body, bool seedRepoConnection = true)
    {
        const long repoId = 10_001L;
        const long installId = 9_001L;
        var parts = slug.Split('/', 2);
        var owner = parts[0];
        var name = parts[1];

        var fakeGitHub = (FakeGitHub)os.Services.GetRequiredService<IModuleIntegrations<GitHubModule>>();
        _ = fakeGitHub.Repository(slug, repoId, installId);
        _ = fakeGitHub.Issue(slug, number, title, body);

        if (seedRepoConnection)
        {
            os.SeedStoredState(
                new NeuronId(OwnerBrain, "github", "connection/github/main"),
                JsonSerializer.Serialize(new
                {
                    status = "Connected",
                    authKind = "app",
                    appId = 77L,
                    installationId = installId,
                    repositoryId = repoId,
                    owner,
                    name,
                    account = slug,
                }));

            os.SeedStoredState(
                new NeuronId(OwnerBrain, "github.repository-index", $"repo-owner/{owner}/{name}"),
                JsonSerializer.Serialize(new
                {
                    keys = new[] { $"{OwnerBrain.Value}/connection/github/main" },
                }));
        }

        var now = os.Clock.GetUtcNow();
        var snapshot = new GitHubIssueState
        {
            RepositoryId = repoId,
            Repository = slug,
            Number = number,
            Title = title,
            Body = body,
            FencedBody = GitHubIssueState.FenceUntrustedBody(slug, repoId, number, "reporter", title, body),
            Url = $"https://github.com/{slug}/issues/{number}",
            IsOpen = true,
            Author = "reporter",
            CreatedAt = now,
            UpdatedAt = now,
            ObservedAt = now,
            Revision = $"rev-{number}",
        };

        var issueKey = GitHubIssueKey.Of(slug, number);
        using (os.Edge.Enter(os.Edge.Module("github", OwnerBrain)))
        {
            os.Brain.Get<IGitHubIssueSync>(issueKey)
                .ApplyInbound(snapshot, eventId: null, action: "seeded", actor: "reporter", comment: null, addedLabels: null, removedLabel: null)
                .GetAwaiter()
                .GetResult();
        }

        return issueKey;
    }

    private static async Task OpenGitHubIssueInboundAsync(TestOS os, string issueKey, string eventId)
    {
        GitHubIssueState snapshot;
        using (os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain)))
        {
            snapshot = await os.Brain.Get<IGitHubIssue>(issueKey).State(Ct);
        }

        using (os.Edge.Enter(os.Edge.Module("github", OwnerBrain)))
        {
            await os.Brain.Get<IGitHubIssueSync>(issueKey).ApplyInbound(
                snapshot,
                eventId,
                action: "opened",
                actor: snapshot.Author,
                comment: null,
                addedLabels: null,
                removedLabel: null);
        }

        await os.Idle();
    }

    private static async Task WaitForCommentAsync(TestOS os, string issueKey, string expectedBody)
    {
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(5))
        {
            await os.Idle();
            var state = await os.Brain.Get<IGitHubIssue>(issueKey).State(Ct);
            if (state.Comments.Any(c => c.Body.Contains(expectedBody, StringComparison.Ordinal)))
            {
                return;
            }

            await Task.Delay(15, Ct);
        }

        var finalState = await os.Brain.Get<IGitHubIssue>(issueKey).State(Ct);
        Assert.Contains(finalState.Comments, c => c.Body.Contains(expectedBody, StringComparison.Ordinal));
    }

    private static async Task<BehaviorScriptManifest> WaitForFaultedManifestAsync(IBehaviorHost host, string scriptId)
    {
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(5))
        {
            var list = await host.ListMounted(Ct);
            var item = list.FirstOrDefault(m => m.ScriptId == scriptId);
            if (item is { Status: BehaviorMountStatus.Faulted })
            {
                return item;
            }

            await Task.Delay(15, Ct);
        }

        var finalList = await host.ListMounted(Ct);
        return Assert.Single(finalList, m => m.ScriptId == scriptId);
    }

    private sealed class PassThroughSecretRedactor : ISecretRedactor
    {
        public static PassThroughSecretRedactor Instance { get; } = new();

        public ValueTask<string?> Redact(string? text, CancellationToken cancellationToken)
            => ValueTask.FromResult(text);

        public ValueTask<int> TailLength(CancellationToken cancellationToken)
            => ValueTask.FromResult(0);
    }
}
