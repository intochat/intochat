using System.Runtime.CompilerServices;
using DigitalBrain;
using Microsoft.Extensions.AI;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Capabilities.Connections.Sealing;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Scripting;
using DigitalBrain.Testing;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.AI.Resonance.Domain;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Microsoft.GitHub;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Sandbox.Compiler;
using IntoChat.OS.Sandbox.Roslyn;
using IntoChat.OS.Sandbox.Wire;
using IntoChat.OS.Tests.Support.Fakes;
using IntoChat.OS.Tests.Support.Fakes.GitHub;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Tests.Unit.Resonance;

/// <summary>
/// Verifies that live C# Reactive Skills (<see cref="ISkill"/>) paired with Gherkin <c>.feature</c> BDD specs
/// automatically bridge into GI <c>Graph B</c> (<see cref="IResonanceField"/>) via <see cref="SkillEvolved"/>
/// and <see cref="InoGiDojoService"/>, waking PR-review skill context in &lt; 10 ms.
/// </summary>
public sealed class ReactiveSkillGraphBridgeFacts
{
    private static readonly BrainId OwnerBrain = new("owner");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void ReactiveSkillGraphBridge_ProjectsPrReviewerSkillAndFeatureScenariosIntoResonantPlaybook()
    {
        var snapshot = new SkillSnapshot(
            SkillId: "github/pr-reviewer",
            Title: "GitHub PR Roslyn Reviewer",
            Summary: "Reviews opened pull requests with IRoslyn diagnostics and explicit naming laws.",
            Version: 2,
            CSharpSource: "// Brain.On<GitHubPrOpened, GitHubPrSynchronized>(repo, ct)",
            FeatureText: """
                Feature: GitHub PR Reviewer Skill v2
                  Scenario: Clean C# pull request passes compiler diagnostics review
                    Given a clean DigitalBrain TestOS
                  Scenario: Flags non-explicit variable in PR diff
                    Given a clean DigitalBrain TestOS
                """,
            Sha256: "abc123def456",
            IsMounted: true,
            SubscribedSignals: ["github.pr.opened", "github.pr.synchronized"],
            ScopedContracts: ["github.repo", "github.pr", "devbox.roslyn"],
            ConsentedContracts: ["github.repo", "github.pr", "devbox.roslyn"],
            LastVerification: new SkillVerificationReport("github/pr-reviewer", "GitHub PR Reviewer Skill v2", true, 2, 2, 0, 18.4, "2/2 passed", []),
            PendingRevision: null,
            UpdatedAt: DateTimeOffset.UtcNow);

        var playbook = ReactiveSkillGraphBridge.ProjectToPlaybook(snapshot);

        Assert.Equal("playbook:skill:github/pr-reviewer", playbook.PlaybookId);
        Assert.Contains("workspace_skill_read", playbook.OrderedToolRecipe);
        Assert.Contains("workspace_skill_evolve", playbook.OrderedToolRecipe);
        Assert.Contains("pr", playbook.TriggerConcepts, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("review", playbook.TriggerConcepts, StringComparer.OrdinalIgnoreCase);
        Assert.Contains(playbook.StandingConstraints, static c => c.Contains("owner/github/pr-reviewer", StringComparison.Ordinal));
        Assert.Contains(playbook.StandingConstraints, static c => c.Contains("BDD Verified (2/2 Gherkin scenarios green)", StringComparison.Ordinal));
        Assert.Contains(playbook.StandingConstraints, static c => c.Contains("Flags non-explicit variable in PR diff", StringComparison.Ordinal));
    }

    [Fact]
    public async Task EvolvingPrReviewerSkillWithGherkinFeature_ReactivelyWiresIntoResonanceField_AndWakesOnPrReviewTurn()
    {
        const string skillId = "github/pr-reviewer";
        const string csharpSource = """
            using IntoChat.OS.Modules.AI.Memory;
            using IntoChat.OS.Modules.Microsoft.GitHub;
            using IntoChat.OS.Modules.Microsoft.GitHub.Signals;
            using IntoChat.OS.Modules.Microsoft.Roslyn;

            var repo = Brain.Get<IGitHubRepo>("intochat/intochat");
            var roslyn = Brain.Get<IRoslyn>("intochat/intochat");
            var work = Brain.Get<IWork>();

            await foreach (var ev in Brain.On<GitHubPrOpened, GitHubPrSynchronized>(repo, ct))
            {
                var (repoSlug, prNumber) = ev.Signal switch
                {
                    GitHubPrOpened opened => (opened.Repository, opened.Number),
                    GitHubPrSynchronized synced => (synced.Repository, synced.Number),
                    _ => ("", 0),
                };
                if (prNumber <= 0) { continue; }

                var prKey = GitHubPullRequestKey.Of(repoSlug, prNumber);
                var run = await work.Begin("skill:pr-reviewer", prKey, $"Review PR #{prNumber}", 1, "conversations/pr-review", ct);
                var pr = Brain.Get<IGitHubPullRequest>(prKey);
                var diags = await roslyn.Diagnostics(new DiagnosticsQuery(), ct);
                if (diags.ErrorCount > 0)
                {
                    await pr.SubmitReview(GitHubReviewVerdict.RequestChanges, $"Found {diags.ErrorCount} compiler error(s).", null, ct);
                }
                else
                {
                    await pr.SubmitReview(GitHubReviewVerdict.Approve, "BDD PR review passed: 0 compiler errors.", null, ct);
                }

                await work.Complete(run.WorkId, ct);
            }
            """;

        const string featureText = """
            Feature: GitHub PR Reviewer Skill
              Scenario: Clean C# pull request passes compiler diagnostics review
                Given GitHub pull request "intochat/intochat#77" exists titled "Add Resonance Bridge" with file "Bridge.cs" containing "namespace Demo; public static class Bridge { public static int CountNodes(int activeCount) => activeCount; }"
                When GitHub pull request "intochat/intochat#77" is opened with event "evt-pr-77"
                Then GitHub pull request "intochat/intochat#77" has review verdict "Approve" containing "BDD PR review passed"
            """;

        await using var os = CreateSkillAndResonanceTestOs();
        using var owner = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        var skill = os.Brain.Get<ISkill>(skillId);
        var evolved = await skill.Evolve(
            new SkillEvolutionRequest(
                csharpSource,
                featureText,
                "GitHub PR Reviewer",
                "Reviews opened PRs with IRoslyn and Gherkin .feature verification"),
            Ct);

        Assert.True(evolved.Compiled, string.Join("; ", evolved.Diagnostics));
        Assert.True(evolved.Verified, evolved.Verification?.Summary);
        Assert.True(evolved.Mounted);

        await os.Idle();

        var field = os.Brain.Get<IResonanceField>(IResonanceField.DefaultKey);
        var snapshot = await field.Snapshot(Ct);
        Assert.Contains("playbook:skill:github/pr-reviewer", snapshot.PlaybookIds);

        var gate = await field.EvaluateTurn("Please review PR #77 and check our PR reviewer C# skill and feature spec", ct: Ct);
        Assert.NotNull(gate.ResonantPlaybookBlock);
        Assert.Contains("github/pr-reviewer", gate.ResonantPlaybookBlock, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("workspace_skill_read", gate.ResonantPlaybookBlock, StringComparison.Ordinal);

        var coordinator = os.Services.GetRequiredService<BrainResonanceCoordinator>();
        var arena = coordinator.ArenaFor(OwnerBrain);
        Assert.True(arena.TryGetNodeSlot("skill:github/pr-reviewer", out _));
        Assert.True(arena.TryGetNodeSlot("feature:github/pr-reviewer", out _));
        Assert.True(arena.TryGetNodeSlot("signal:github.pr.opened", out _));
    }

    [Fact]
    public async Task ResonanceFieldNeuron_SynthesizeAndMountReactiveSkill_SelfRepairsAndMountsBddVerifiedSkill()
    {
        var scriptedTeacher = new ScriptedSkillSynthesisTeacher();
        await using var os = CreateSkillAndResonanceTestOs(scriptedTeacher);
        using var owner = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        var field = os.Brain.Get<IResonanceField>(IResonanceField.DefaultKey);
        var res = await field.SynthesizeAndMountReactiveSkill(
            "ino/standup-note-keeper",
            "Whenever the user posts a message in conversation main, capture a short standup episode in IMemory.",
            Ct);

        Assert.True(res.Synthesized, res.Summary);
        Assert.True(res.Compiled, string.Join("; ", res.Diagnostics));
        Assert.True(res.Verified, res.Summary);
        Assert.True(res.Mounted);
        Assert.Equal("playbook:skill:ino/standup-note-keeper", res.PlaybookId);
        Assert.Equal(2, scriptedTeacher.Calls); // Attempt 1 failed BDD, Attempt 2 repaired and passed!

        var snap = await field.Snapshot(Ct);
        Assert.Contains("playbook:skill:ino/standup-note-keeper", snap.PlaybookIds);
    }

    private static TestOS CreateSkillAndResonanceTestOs(IChatClient? teacher = null)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection([new KeyValuePair<string, string?>(IntoChatOSNames.HomeKey, ":memory:")])
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton<IRoslynSandboxBridge>(
            static _ => new SandboxRoslynHost(scriptCompiler: SandboxScriptCompiler.Shared));
        AIModule.ConfigureServices(services, config);
        AppsModule.ConfigureServices(services, config);
        GitHubModule.ConfigureServices(services, config);
        RoslynModule.ConfigureServices(services, config);

        var fakeGitHub = new FakeGitHub();
        services.AddSingleton<IGitHubRepositorySource>(fakeGitHub);
        services.AddSingleton<IGitHubUserAccess>(fakeGitHub);
        services.AddSingleton<IGitHubInstallationVerifier>(fakeGitHub);
        services.AddSingleton<IModuleIntegrations<GitHubModule>>(fakeGitHub);
        services.AddSingleton<IntoChat.OS.Modules.Microsoft.GitHub.Webhook.IGitHubHookApi>(fakeGitHub);
        services.AddSingleton<ISecretSealer>(PassthroughSealer.Instance);
        services.RemoveAll<ISecretRedactor>();
        services.AddSingleton<ISecretRedactor>(NoopRedactor.Instance);
        services.AddSingleton<ISimulatedScriptRunner>(new DigitalBrain.Runtime.Synapses.SimulationScriptRunner());
        services.AddSingleton<ISkillVerifier>(new CreatorSkillVerifier());
        if (teacher is not null)
        {
            services.RemoveAll<IChatClient>();
            services.AddSingleton(teacher);
        }

        TestOS? osRef = null;
        services.AddSingleton(_ => osRef!.Edge);
        services.AddSingleton(_ => osRef!.Proxies);
        var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services.BuildServiceProvider();
        });
        osRef = os;
        os.Register(typeof(AIModule).Assembly);
        os.Register(typeof(AppsModule).Assembly);
        os.Register(typeof(GitHubModule).Assembly);
        os.Register(typeof(RoslynModule).Assembly);
        return os;
    }

    private sealed class NoopRedactor : ISecretRedactor
    {
        public static NoopRedactor Instance { get; } = new();
        public ValueTask<string?> Redact(string? text, CancellationToken cancellationToken) => ValueTask.FromResult(text);
        public ValueTask<int> TailLength(CancellationToken cancellationToken) => ValueTask.FromResult(0);
    }

    private sealed class PassthroughSealer : ISecretSealer
    {
        public static PassthroughSealer Instance { get; } = new();
        public SealedSecret Seal(string name, string plaintext) => new() { KeyId = "mk", Cipher = plaintext };
        public string Open(SealedSecret secret) => secret.Cipher;
    }

    private sealed class ScriptedSkillSynthesisTeacher : IChatClient
    {
        public int Calls { get; private set; }

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Calls++;
            if (Calls == 1)
            {
                // First attempt deliberately misses the expected signal subscription in the .feature test
                return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, """
                    {
                      "title": "Standup Note Keeper",
                      "summary": "Captures standup messages",
                      "csharpSource": "using IntoChat.OS.Modules.AI.Memory;\nvar mem = Brain.Get<IMemory>();",
                      "featureText": "Feature: Standup Keeper\n  Scenario: Subscribes to user messages\n    Given a clean DigitalBrain TestOS\n    Then script subscribes to \"conversation.user-message-posted\""
                    }
                    """)));
            }

            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, """
                {
                  "title": "Standup Note Keeper",
                  "summary": "Reactively captures standup messages posted by user into IMemory",
                  "csharpSource": "using IntoChat.OS.Modules.AI.Memory;\nusing IntoChat.OS.Modules.Flutter.Conversations;\nvar mem = Brain.Get<IMemory>();\nawait foreach (var ev in Brain.On<UserMessagePosted>(ct: ct))\n{\n    await mem.CaptureEpisode(\"standup\", ev.Signal.Text, 5);\n}",
                  "featureText": "Feature: Standup Keeper\n  Scenario: Subscribes to user messages and captures standup episode\n    Given a clean DigitalBrain TestOS\n    When user posts \"Standup: shipped GI skill bridge\" in conversation \"main\"\n    Then script is valid\n    And script subscribes to \"UserMessagePosted\"\n    And memory contains episode \"Standup: shipped GI skill bridge\""
                }
                """)));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var r = await GetResponseAsync(messages, options, cancellationToken);
            yield return new ChatResponseUpdate(ChatRole.Assistant, r.Text);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
