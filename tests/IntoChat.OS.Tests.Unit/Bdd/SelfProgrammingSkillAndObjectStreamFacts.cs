using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Capabilities.Connections.Sealing;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Invocation;
using DigitalBrain.Testing;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Google.Gmail;
using IntoChat.OS.Modules.Microsoft.GitHub;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Tests.Support.Fakes;
using IntoChat.OS.Tests.Support.Fakes.GitHub;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Bdd.Tests.Unit;

public sealed class SelfProgrammingSkillAndObjectStreamFacts
{
    private static readonly BrainId OwnerBrain = new("owner");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task InoSelfProgramsLiveGitHubPrReviewSkill_WithObjectScopedRepoStream_FactualRoslynSymbolsAndReferences_BddVerification_AndHotMount()
    {
        const string skillId = "github/pr-reviewer";

        // v1 skill: subscribes directly to the real-world GitHubRepo twin proxy via Brain.On<GitHubPrOpened, GitHubPrSynchronized>(repo),
        // tracks durable work via IWork, checks compiler diagnostics via IRoslyn, and submits a PR review via IGitHubPullRequest.
        const string v1Source = """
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
                if (prNumber <= 0)
                {
                    continue;
                }

                var prKey = GitHubPullRequestKey.Of(repoSlug, prNumber);
                var run = await work.Begin("skill:pr-reviewer", prKey, $"Review PR #{prNumber}", 2, "conversations/pr-review", ct);
                var pr = Brain.Get<IGitHubPullRequest>(prKey);
                var diags = await roslyn.Diagnostics(new DiagnosticsQuery(), ct);
                await work.Advance(run.WorkId, 1, ev.Sequence, ct);

                if (diags.ErrorCount > 0)
                {
                    await pr.SubmitReview(GitHubReviewVerdict.RequestChanges, $"Found {diags.ErrorCount} compiler error(s).", null, ct);
                }
                else
                {
                    await pr.SubmitReview(GitHubReviewVerdict.Approve, "v1 review passed: 0 compiler errors.", null, ct);
                }

                await work.Complete(run.WorkId, ct);
            }
            """;

        const string v1Feature = """
            Feature: GitHub PR Reviewer Skill v1
              Scenario: Clean C# pull request passes compiler diagnostics review
                Given GitHub pull request "intochat/intochat#10" exists titled "Add OrderTotal" with file "OrderPricing.cs" containing "namespace Demo; public static class OrderPricing { public static decimal CalculateTotal(decimal subtotal) => subtotal * 1.2m; }"
                When GitHub pull request "intochat/intochat#10" is opened with event "evt-pr-10"
                Then GitHub pull request "intochat/intochat#10" has review verdict "Approve" containing "v1 review passed"
            """;

        // v2 skill: user tells Ino in chat:
        // "when reviewing PRs, also check that every variable and function name is explicit and referenced"
        // Notice IRoslyn has ZERO .ReviewCode policy: all naming & reference rules live in the C# skill
        // querying factual IRoslyn.FindSymbols(..., IncludeLocals: true) + IRoslyn.References(...)!
        const string v2Source = """
            using IntoChat.OS.Modules.AI.Memory;
            using IntoChat.OS.Modules.Microsoft.GitHub;
            using IntoChat.OS.Modules.Microsoft.GitHub.Signals;
            using IntoChat.OS.Modules.Microsoft.Roslyn;

            static bool IsNonExplicitName(string name)
                => name.Length <= 2 || name is "tmp" or "temp" or "val" or "obj" or "data" or "foo" or "bar" or "fn";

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
                if (prNumber <= 0)
                {
                    continue;
                }

                var prKey = GitHubPullRequestKey.Of(repoSlug, prNumber);
                var run = await work.Begin("skill:pr-reviewer", prKey, $"Review PR #{prNumber}", 2, "conversations/pr-review", ct);
                var pr = Brain.Get<IGitHubPullRequest>(prKey);
                var diags = await roslyn.Diagnostics(new DiagnosticsQuery(), ct);
                var symbols = await roslyn.FindSymbols(new SymbolSearch(Query: "", Limit: 100, IncludeLocals: true), ct);

                var findings = new List<GitHubInlineComment>();
                foreach (var sym in symbols.Items)
                {
                    if (sym.Kind is not ("Method" or "Local" or "Parameter" or "Field" or "Property"))
                    {
                        continue;
                    }

                    if (IsNonExplicitName(sym.Name))
                    {
                        findings.Add(new GitHubInlineComment(sym.Path, sym.Line, $"NAMING: {sym.Kind} '{sym.Name}' is not explicit."));
                    }

                    if (sym.Kind is "Local" or "Parameter" or "Method")
                    {
                        var refs = await roslyn.References(new ReferenceSearch(sym.Id, Limit: 20), ct);
                        if (refs.TotalCount == 0)
                        {
                            findings.Add(new GitHubInlineComment(sym.Path, sym.Line, $"UNREFERENCED: {sym.Kind} '{sym.Name}' is never referenced."));
                        }
                    }
                }

                await work.Advance(run.WorkId, 1, ev.Sequence, ct);

                if (diags.ErrorCount > 0 || findings.Count > 0)
                {
                    var summary = $"Requested changes: {diags.ErrorCount} compiler error(s), {findings.Count} naming/reference issue(s).";
                    await pr.SubmitReview(GitHubReviewVerdict.RequestChanges, summary, findings.ToArray(), ct);
                }
                else
                {
                    await pr.SubmitReview(GitHubReviewVerdict.Approve, "v2 review passed: explicit and referenced symbols.", null, ct);
                }

                await work.Complete(run.WorkId, ct);
            }
            """;

        const string v2Feature = """"
            Feature: GitHub PR Reviewer Skill v2
              Scenario: Flags non-explicit variable and unreferenced helper function in PR
                Given GitHub pull request "intochat/intochat#11" exists titled "Draft pricing helper" with C# file "OrderPricing.cs":
                  """
                  namespace Demo;
                  public static class OrderPricing
                  {
                      public static decimal ComputeInvoiceTotal(decimal subtotalAmount)
                      {
                          var x = subtotalAmount * 1.2m;
                          var unusedDiscount = 5m;
                          return x;
                      }

                      private static void HelperDeadCode() { }
                  }
                  """
                When GitHub pull request "intochat/intochat#11" is opened with event "evt-pr-11"
                Then GitHub pull request "intochat/intochat#11" has review verdict "RequestChanges" containing "NAMING: Local 'x' is not explicit."
                And GitHub pull request "intochat/intochat#11" has review verdict "RequestChanges" containing "UNREFERENCED: Local 'unusedDiscount' is never referenced."
                And GitHub pull request "intochat/intochat#11" has review verdict "RequestChanges" containing "UNREFERENCED: Method 'HelperDeadCode' is never referenced."
            """";

        var tempRepoDir = Path.Combine(Path.GetTempPath(), "intochat-live-pr-review-" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(tempRepoDir);
        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(tempRepoDir, "InvoiceCalculator.cs"),
                """
                namespace LiveRepo;

                public static class InvoiceCalculator
                {
                    public static decimal CalculateGrossAmount(decimal netAmount)
                    {
                        var t = netAmount * 1.21m;
                        var orphanBuffer = 42m;
                        return t;
                    }

                    private static void UnusedHelperRoutine()
                    {
                    }
                }
                """,
                Encoding.UTF8,
                Ct);

            await using var os = CreateFullTestOs();
            SeedGitHubRepoAndPullRequests(os);

            using var owner = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));
            _ = await os.Brain.Get<IRoslyn>("intochat/intochat").Open(new OpenWorkspace(tempRepoDir));

            // 1. Mount v1 via ISkill registry (verifies v1Feature in-memory on TestOS first, then mounts on IBehaviorHost).
            var skill = os.Brain.Get<ISkill>(skillId);
            var evolveV1 = await skill.Evolve(new SkillEvolutionRequest(v1Source, v1Feature, "GitHub PR Reviewer", "Reviews opened PRs"), Ct);
            Assert.True(evolveV1.Compiled, string.Join("; ", evolveV1.Diagnostics));
            Assert.True(evolveV1.Verified, evolveV1.Verification?.Summary);
            Assert.True(evolveV1.Mounted);
            Assert.Equal(1, evolveV1.Version);
            Assert.Contains("github.pr.opened", evolveV1.SubscribedSignals);
            Assert.Contains("github.pr.synchronized", evolveV1.SubscribedSignals);

            // Verify object-scoped stream isolation: opening a PR on DIFFERENT repo "other/repo#99" does NOT trigger the skill!
            await OpenPullRequestInboundAsync(os, "other/repo#99", "evt-other-99");
            var otherPrState = await os.Brain.Get<IGitHubPullRequest>("other/repo#99").State(Ct);
            Assert.Empty(otherPrState.Reviews);

            // 2. Ino reads the live skill via ISkill.Read(), evolves both C# + .feature to v2, verifies on TestOS, and hot-mounts!
            var liveSnapshot = await skill.Read(Ct);
            Assert.Equal(1, liveSnapshot.Version);
            Assert.True(liveSnapshot.IsMounted);
            Assert.Contains("Brain.On<GitHubPrOpened, GitHubPrSynchronized>(repo", liveSnapshot.CSharpSource, StringComparison.Ordinal);

            var evolveV2 = await skill.Evolve(
                new SkillEvolutionRequest(
                    v2Source,
                    v2Feature,
                    liveSnapshot.Title,
                    "Checks diagnostics plus explicit & referenced variables and functions"),
                Ct);
            Assert.True(evolveV2.Compiled, string.Join("; ", evolveV2.Diagnostics));
            Assert.True(evolveV2.Verified, evolveV2.Verification?.Summary);
            Assert.True(evolveV2.Mounted);
            Assert.Equal(2, evolveV2.Version);

            // 3. Open PR #42 on "intochat/intochat" in the live brain and verify hot-mounted v2 reviews it using factual IRoslyn + IWork!
            await OpenPullRequestInboundAsync(os, "intochat/intochat#42", "evt-live-pr-42");

            await AsyncWait.EventuallyAsync(
                async () => (await os.Brain.Get<IGitHubPullRequest>("intochat/intochat#42").State(Ct)).Reviews.Length == 1,
                TimeSpan.FromSeconds(5),
                "Expected hot-mounted v2 PR reviewer skill to submit a review on intochat/intochat#42.",
                beforeCheck: () => os.Idle(),
                ct: Ct);

            var pr42State = await os.Brain.Get<IGitHubPullRequest>("intochat/intochat#42").State(Ct);
            var review = Assert.Single(pr42State.Reviews);
            Assert.Equal(GitHubReviewVerdict.RequestChanges, review.Verdict);

            var fakeGitHub = (FakeGitHub)os.Services.GetRequiredService<IModuleIntegrations<GitHubModule>>();
            var workItems = await os.Brain.Get<IWork>().List(Ct);
            var completedWork = Assert.Single(workItems, w => w.Key == "intochat/intochat#42");
            Assert.Equal("completed", completedWork.Phase);
            Assert.Contains("naming/reference issue(s)", review.Body, StringComparison.Ordinal);
            Assert.NotEmpty(fakeGitHub.SubmittedReviews);
        }
        finally
        {
            if (Directory.Exists(tempRepoDir))
            {
                Directory.Delete(tempRepoDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task ObjectScopedGmailTwinStream_AddressesMailboxDirectly_AndIgnoresOtherMailboxes()
    {
        const string skillId = "gmail/support-auto-draft";
        const string supportSkillSource = """
            using IntoChat.OS.Modules.Google.Gmail;

            var supportEmail = Brain.Get<IGmail>("support@intochat.io");
            await foreach (var ev in Brain.On<MailReceived>(supportEmail, ct))
            {
                var inbox = await supportEmail.ReadInbox(new GmailInboxRequest(PageSize: 5), ct);
                if (inbox.Value is { Messages.Length: > 0 } page)
                {
                    var latest = page.Messages[0];
                    var preview = await supportEmail.PreviewDraft(
                        new GmailDraftRequest([latest.From ?? "customer@example.com"], [], [], $"Re: {latest.Subject}", "Thanks for contacting IntoChat support!"),
                        ct);
                    if (preview.Value is { } prepared)
                    {
                        _ = await supportEmail.CreateDraft(new GmailCreateDraftRequest(prepared.PreviewId, $"req-{ev.Signal.HistoryId}"), ct);
                    }
                }
            }
            """;

        const string supportFeature = """
            Feature: Support Gmail Mailbox Auto-Draft
              Scenario: Support mailbox wakeup prepares and creates one reply draft
                Given Gmail mailbox "support@intochat.io" is connected
                When Gmail mailbox "support@intochat.io" receives mail wakeup "501"
                Then Gmail mailbox "support@intochat.io" has 1 created drafts
            """;

        var gmailApi = new FakeSupportGmailApi();
        await using var os = CreateFullTestOs(gmailApi);
        SeedConnectedGmailMailbox(os, "c-support", "support@intochat.io");
        SeedConnectedGmailMailbox(os, "c-sales", "sales@intochat.io");

        using var owner = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));
        var skill = os.Brain.Get<ISkill>(skillId);
        var evolved = await skill.Evolve(new SkillEvolutionRequest(supportSkillSource, supportFeature, "Support Auto-Draft"), Ct);

        Assert.True(evolved.Compiled, string.Join("; ", evolved.Diagnostics));
        Assert.True(evolved.Verified, evolved.Verification?.Summary);
        Assert.True(evolved.Mounted);

        // 1. Wakeup on sales@intochat.io must NOT trigger the support@intochat.io stream!
        using (os.Edge.Enter(os.Edge.Module("gmail", OwnerBrain)))
        {
            await os.Brain.Get<IGmailInbound>("sales@intochat.io")
                .PublishMailboxWakeup(new MailReceived("sales@intochat.io", "900"));
        }

        await os.Idle();
        Assert.Equal(0, gmailApi.DraftsCreated);

        // 2. Wakeup on support@intochat.io triggers Brain.On<MailReceived>(supportEmail, ct) and creates 1 draft!
        using (os.Edge.Enter(os.Edge.Module("gmail", OwnerBrain)))
        {
            await os.Brain.Get<IGmailInbound>("support@intochat.io")
                .PublishMailboxWakeup(new MailReceived("support@intochat.io", "901"));
        }

        await AsyncWait.EventuallyAsync(
            () => Task.FromResult(gmailApi.DraftsCreated == 1),
            TimeSpan.FromSeconds(5),
            "Expected support@intochat.io object-scoped stream to create 1 Gmail draft.",
            beforeCheck: () => os.Idle(),
            ct: Ct);
    }

    private static TestOS CreateFullTestOs(IGmailApi? gmailApi = null)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection([new KeyValuePair<string, string?>(IntoChat.OS.Host.Configuration.IntoChatOSNames.HomeKey, ":memory:")])
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton<IntoChat.OS.Sandbox.Wire.IRoslynSandboxBridge>(
            static _ => new IntoChat.OS.Sandbox.Roslyn.SandboxRoslynHost(
                scriptCompiler: IntoChat.OS.Sandbox.Compiler.SandboxScriptCompiler.Shared));
        AIModule.ConfigureServices(services, config);
        AppsModule.ConfigureServices(services, config);
        GitHubModule.ConfigureServices(services, config);
        RoslynModule.ConfigureServices(services, config);
        GmailModule.ConfigureServices(services, config);

        var fakeGitHub = new FakeGitHub();
        services.AddSingleton<IGitHubRepositorySource>(fakeGitHub);
        services.AddSingleton<IGitHubUserAccess>(fakeGitHub);
        services.AddSingleton<IGitHubInstallationVerifier>(fakeGitHub);
        services.AddSingleton<IModuleIntegrations<GitHubModule>>(fakeGitHub);
        services.AddSingleton<IntoChat.OS.Modules.Microsoft.GitHub.Webhook.IGitHubHookApi>(fakeGitHub);
        services.AddSingleton<IModuleIntegrations<GmailModule>>(FakeGmailIntegrations.Instance);
        services.AddSingleton<ISecretSealer>(PassthroughSealer.Instance);
        if (gmailApi is not null)
        {
            services.RemoveAll<IGmailApi>();
            services.AddSingleton<IGmailApi>(gmailApi);
        }

        services.RemoveAll<ISecretRedactor>();
        services.AddSingleton<ISecretRedactor>(NoopRedactor.Instance);
        services.AddSingleton<DigitalBrain.Scripting.ISimulatedScriptRunner>(new DigitalBrain.Runtime.Synapses.SimulationScriptRunner());
        services.AddSingleton<ISkillVerifier>(new CreatorSkillVerifier());
        var provider = services.BuildServiceProvider();

        var os = TestOS.Local(options =>
        {
            options.DefaultBrain = OwnerBrain;
            options.Services = provider;
        });
        os.Register(typeof(AIModule).Assembly);
        os.Register(typeof(AppsModule).Assembly);
        os.Register(typeof(GitHubModule).Assembly);
        os.Register(typeof(RoslynModule).Assembly);
        return os;
    }

    private static void SeedGitHubRepoAndPullRequests(TestOS os)
    {
        var fakeGitHub = (FakeGitHub)os.Services.GetRequiredService<IModuleIntegrations<GitHubModule>>();
        _ = fakeGitHub.Repository("intochat/intochat", 10_001L, 9_001L);
        _ = fakeGitHub.PullRequest("intochat/intochat", 42, "1111111111111111111111111111111111111111", "Update InvoiceCalculator");

        _ = fakeGitHub.Repository("other/repo", 10_002L, 9_002L);
        _ = fakeGitHub.PullRequest("other/repo", 99, "1111111111111111111111111111111111111111", "Unrelated repo PR");

        os.SeedStoredState(
            new NeuronId(OwnerBrain, "github", "connection/github/main"),
            JsonSerializer.Serialize(new
            {
                status = "Connected",
                authKind = "app",
                appId = 77L,
                installationId = 9_001L,
                repositoryId = 10_001L,
                owner = "intochat",
                name = "intochat",
                account = "intochat/intochat",
            }));

        os.SeedStoredState(
            new NeuronId(OwnerBrain, "github.repository-index", "repo-owner/intochat/intochat"),
            JsonSerializer.Serialize(new { keys = new[] { $"{OwnerBrain.Value}/connection/github/main" } }));

        os.SeedStoredState(
            new NeuronId(OwnerBrain, "github", "connection/github/other"),
            JsonSerializer.Serialize(new
            {
                status = "Connected",
                authKind = "app",
                appId = 77L,
                installationId = 9_002L,
                repositoryId = 10_002L,
                owner = "other",
                name = "repo",
                account = "other/repo",
            }));

        os.SeedStoredState(
            new NeuronId(OwnerBrain, "github.repository-index", "repo-owner/other/repo"),
            JsonSerializer.Serialize(new { keys = new[] { $"{OwnerBrain.Value}/connection/github/other" } }));

        SeedPullRequestSnapshot(os, "intochat/intochat", 10_001L, 42, "Update InvoiceCalculator");
        SeedPullRequestSnapshot(os, "other/repo", 10_002L, 99, "Unrelated repo PR");
    }

    private static void SeedPullRequestSnapshot(TestOS os, string slug, long repoId, int number, string title)
    {
        var now = os.Clock.GetUtcNow();
        var prState = new GitHubPrState
        {
            RepositoryId = repoId,
            Repository = slug,
            Number = number,
            Title = title,
            Body = title,
            FencedBody = title,
            Url = $"https://github.com/{slug}/pull/{number}",
            IsOpen = true,
            Author = "contributor",
            HeadBranch = $"feature/pr-{number}",
            BaseBranch = "main",
            HeadSha = "1111111111111111111111111111111111111111",
            BaseSha = "0000000000000000000000000000000000000000",
            CiSha = "1111111111111111111111111111111111111111",
            CreatedAt = now,
            UpdatedAt = now,
            ObservedAt = now,
            Revision = $"rev-{number}",
        };

        using (os.Edge.Enter(os.Edge.Module("github", OwnerBrain)))
        {
            os.Brain.Get<IGitHubPullRequestSync>(GitHubPullRequestKey.Of(slug, number))
                .ApplyInbound(prState, eventId: null, eventKind: "seeded", actor: "contributor", review: null, comment: null, requestedReviewer: null)
                .GetAwaiter()
                .GetResult();
        }
    }

    private static async Task OpenPullRequestInboundAsync(TestOS os, string prKey, string eventId)
    {
        GitHubPrState snapshot;
        using (os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain)))
        {
            snapshot = await os.Brain.Get<IGitHubPullRequest>(prKey).State(Ct);
        }

        using (os.Edge.Enter(os.Edge.Module("github", OwnerBrain)))
        {
            await os.Brain.Get<IGitHubPullRequestSync>(prKey)
                .ApplyInbound(snapshot, eventId, "opened", snapshot.Author, review: null, comment: null, requestedReviewer: null, Ct);
        }

        await os.Idle();
    }

    private static void SeedConnectedGmailMailbox(TestOS os, string connectionId, string emailAddress)
    {
        var connKey = $"connection/gmail/{connectionId}";
        var normalized = emailAddress.ToLowerInvariant();
        os.SeedStoredState(
            new NeuronId(OwnerBrain, "gmail", connKey),
            JsonSerializer.Serialize(
                new GmailState
                {
                    AuthMethodId = "google-oauth-compose",
                    Status = ConnectionStatus.Connected,
                    GrantGeneration = 1,
                    BoundMailbox = normalized,
                    Account = normalized,
                    PageTokenKey = Enumerable.Range(1, 32).Select(static i => (byte)i).ToArray(),
                    Scopes = $"{GmailScopes.Read} https://www.googleapis.com/auth/gmail.compose",
                    Secrets = new Dictionary<string, SealedSecret>(StringComparer.Ordinal)
                    {
                        ["access"] = new() { KeyId = "mk", Cipher = "token-1" },
                    },
                },
                RuntimeProtocol.OptionsFor(typeof(GmailState))));

        os.SeedStoredState(
            new NeuronId(OwnerBrain, "gmail.mailbox-index", $"mailbox/{normalized}"),
            JsonSerializer.Serialize(new { keys = new[] { connKey } }));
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

    private sealed class FakeGmailIntegrations : IModuleIntegrations<GmailModule>
    {
        public static FakeGmailIntegrations Instance { get; } = new();
        public IIntegrationHandle Get(string integrationId) => new Handle(integrationId);

        private sealed class Handle(string integrationId) : IIntegrationHandle
        {
            public string IntegrationId => integrationId;
            public Task<IntegrationSnapshot> ReadAsync(CancellationToken cancellationToken = default)
                => Task.FromResult(new IntegrationSnapshot { IntegrationId = integrationId, Status = IntegrationStatus.Unconfigured });
            public Task<string> ReadSecretAsync(string field, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<ReleasedIntegration> ReleaseAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        }
    }

    private sealed class FakeSupportGmailApi : IGmailApi
    {
        private int _draftsCreated;
        public int DraftsCreated => Volatile.Read(ref _draftsCreated);

        public Task<GoogleDraftWriteResult> CreateDraftAsync(string accessToken, GoogleCallContext context, byte[] mime, CancellationToken ct)
            => Task.FromResult(new GoogleDraftWriteResult(GoogleWriteOutcome.Succeeded, DraftId: $"draft-{Interlocked.Increment(ref _draftsCreated)}"));

        public Task<GoogleApiResult<GoogleMessagePage>> ListMessagesAsync(string accessToken, GoogleCallContext context, int take, string? pageToken, CancellationToken ct)
            => Task.FromResult(new GoogleApiResult<GoogleMessagePage>(new GoogleMessagePage([new GoogleMessageReference("m-1", "t-1")], null), null, null));

        public Task<GoogleApiResult<GoogleMessageMetadata>> ReadMetadataAsync(string accessToken, GoogleCallContext context, string messageId, CancellationToken ct)
            => Task.FromResult(new GoogleApiResult<GoogleMessageMetadata>(
                new GoogleMessageMetadata(messageId, "t-1", ["INBOX", "UNREAD"], DateTimeOffset.UtcNow, "Help with workspace", "alice@customer.io", "support@intochat.io", null, "Question"),
                null,
                null));

        public Task<GoogleApiResult<GoogleMessageContent>> ReadMessageAsync(string accessToken, GoogleCallContext context, string messageId, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<GoogleApiResult<GoogleProfile>> ProfileAsync(string accessToken, GoogleCallContext context, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<GoogleApiResult<GoogleWatch>> WatchAsync(string accessToken, GoogleCallContext context, string topic, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<GoogleApiResult<GoogleUnit>> StopAsync(string accessToken, GoogleCallContext context, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<GoogleApiResult<GoogleHistoryPage>> HistoryAsync(string accessToken, GoogleCallContext context, string startHistoryId, string? pageToken, int take, CancellationToken ct)
            => throw new NotSupportedException();
    }
}
