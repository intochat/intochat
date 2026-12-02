using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using DigitalBrain.Testing.Bdd;
using IntoChat.OS.Apps.Ino;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Linear;
using IntoChat.OS.Modules.Microsoft.GitHub;
using IntoChat.OS.Modules.Microsoft.GitHub.Signals;
using IntoChat.OS.Tests.Support.Fakes;
using IntoChat.OS.Tests.Support.Fakes.GitHub;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Reqnroll;

namespace IntoChat.OS.Bdd.Tests.Unit.Bindings;

[Binding]
public sealed class OsTwinSteps
{
    private static readonly BrainId OwnerBrain = new("owner");
    private readonly TestOsBddContext _context;
    private int _clientMessageSequence;

    public OsTwinSteps(TestOsBddContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    [BeforeScenario(Order = 0)]
    public void ConfigureScenarioOptions()
    {
        EnsureOptionsConfigured();
    }

    [Given(@"Default Ino behaviors are active")]
    public void GivenDefaultInoBehaviorsAreActive()
    {
        EnsureOsTwinsInitialized();
        _ = _context.EnsureInitialized("ino-default-behaviors", static os =>
        {
            os.Register<InoDefaultBehaviorsNeuron>();
            os.Register<InoReplyBehaviorNeuron>();
            os.Register<InoMemoryConsolidatorBehaviorNeuron>();
        });
    }

    [Given(@"the GitHub issue pre-review behavior is active")]
    public void GivenTheGitHubIssuePreReviewBehaviorIsActive()
    {
        EnsureOsTwinsInitialized();
        _ = _context.EnsureInitialized("github-prereview-behavior", static os =>
        {
            os.Register<GitHubIssuePreReviewBehaviorNeuron>();
        });
    }

    [Given(@"GitHub repository ""(.*)"" is connected")]
    public void GivenGitHubRepositoryIsConnected(string repositorySlug)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositorySlug);
        EnsureOsTwinsInitialized();
        _ = EnsureGitHubRepoConnected(repositorySlug);
    }

    [Given(@"GitHub issue ""(.*)"" exists titled ""(.*)"" with body ""(.*)""")]
    public async Task GivenGitHubIssueExistsTitledWithBody(string issueKey, string title, string body)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(issueKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        EnsureOsTwinsInitialized();

        if (!GitHubIssueKey.TryParse(issueKey, out var owner, out var repo, out var number))
        {
            throw new ArgumentException($"Invalid GitHub issue key '{issueKey}'. Expected 'owner/repo#number'.", nameof(issueKey));
        }

        var slug = $"{owner}/{repo}";
        var (repoId, _) = EnsureGitHubRepoConnected(slug);
        var fakeGitHub = GetFakeGitHub(_context.Os);
        _ = fakeGitHub.Issue(slug, number, title, body);

        var now = _context.Clock.GetUtcNow();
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

        using (_context.Os.Edge.Enter(_context.Os.Edge.Module("github", OwnerBrain)))
        {
            var sync = _context.Brain.Get<IGitHubIssueSync>(GitHubIssueKey.Of(slug, number));
            await sync.ApplyInbound(snapshot, eventId: null, action: "opened", actor: "reporter", comment: null, addedLabels: null, removedLabel: null).ConfigureAwait(false);
        }

        await _context.IdleAsync().ConfigureAwait(false);
    }

    [When(@"GitHub issue ""(.*)"" is opened with event ""(.*)""")]
    public async Task WhenGitHubIssueIsOpenedWithEvent(string issueKey, string eventId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(issueKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(eventId);
        EnsureOsTwinsInitialized();

        var normalizedKey = NormalizeGitHubIssueKey(issueKey);
        IntoChat.OS.Modules.Microsoft.GitHub.GitHubIssueState snapshot;
        using (EnterOwner())
        {
            snapshot = await _context.Brain.Get<IGitHubIssue>(normalizedKey).State().ConfigureAwait(false);
        }

        using (_context.Os.Edge.Enter(_context.Os.Edge.Module("github", OwnerBrain)))
        {
            var sync = _context.Brain.Get<IGitHubIssueSync>(normalizedKey);
            await sync.ApplyInbound(
                snapshot,
                eventId,
                action: "opened",
                actor: snapshot.Author,
                comment: null,
                addedLabels: null,
                removedLabel: null).ConfigureAwait(false);
        }

        await _context.IdleAsync().ConfigureAwait(false);
    }

    [When(@"GitHub webhook ""(.*)"" delivers comment ""(.*)"" on issue ""(.*)""")]
    public async Task WhenGitHubWebhookDeliversCommentOnIssue(string eventId, string commentBody, string issueKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventId);
        ArgumentException.ThrowIfNullOrWhiteSpace(commentBody);
        ArgumentException.ThrowIfNullOrWhiteSpace(issueKey);
        EnsureOsTwinsInitialized();

        var normalizedKey = NormalizeGitHubIssueKey(issueKey);
        IntoChat.OS.Modules.Microsoft.GitHub.GitHubIssueState snapshot;
        using (EnterOwner())
        {
            snapshot = await _context.Brain.Get<IGitHubIssue>(normalizedKey).State().ConfigureAwait(false);
        }
        var commentId = Math.Abs((long)StringComparer.Ordinal.GetHashCode(eventId)) + 10_000L;
        var inboundComment = new GitHubComment(
            commentId,
            "octocat",
            commentBody,
            GitHubIssueState.FenceUntrustedComment(snapshot.Repository, snapshot.RepositoryId, snapshot.Number, commentId, "octocat", commentBody),
            $"https://github.com/{snapshot.Repository}/issues/{snapshot.Number}#issuecomment-{commentId}",
            _context.Clock.GetUtcNow());

        using (_context.Os.Edge.Enter(_context.Os.Edge.Module("github", OwnerBrain)))
        {
            var sync = _context.Brain.Get<IGitHubIssueSync>(normalizedKey);
            await sync.ApplyInbound(
                snapshot,
                eventId,
                action: "commented",
                actor: "octocat",
                comment: inboundComment,
                addedLabels: null,
                removedLabel: null).ConfigureAwait(false);
        }

        await _context.IdleAsync().ConfigureAwait(false);
    }

    [Then(@"GitHub issue ""(.*)"" has (\d+) comments containing ""(.*)""")]
    public async Task ThenGitHubIssueHasCommentsContaining(string issueKey, int expectedCount, string expectedText)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(issueKey);
        ArgumentOutOfRangeException.ThrowIfNegative(expectedCount);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedText);

        await _context.IdleAsync().ConfigureAwait(false);
        var normalizedKey = NormalizeGitHubIssueKey(issueKey);
        IntoChat.OS.Modules.Microsoft.GitHub.GitHubIssueState state;
        using (EnterOwner())
        {
            state = await _context.Brain.Get<IGitHubIssue>(normalizedKey).State().ConfigureAwait(false);
        }
        var actualCount = state.Comments.Count(c => c.Body.Contains(expectedText, StringComparison.Ordinal));
        if (actualCount != expectedCount)
        {
            throw new BddAssertionException(
                $"Expected GitHub issue \"{normalizedKey}\" to have {expectedCount} comment(s) containing \"{expectedText}\", but found {actualCount} (total comments: {state.Comments.Length}).");
        }
    }

    [When(@"user posts ""(.*)"" in conversation ""(.*)""")]
    public async Task WhenUserPostsInConversation(string messageText, string conversationKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageText);
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationKey);
        EnsureOsTwinsInitialized();

        var key = NormalizeConversationKey(conversationKey);
        var clientMessageId = string.Create(CultureInfo.InvariantCulture, $"bdd-msg-{Interlocked.Increment(ref _clientMessageSequence)}");
        using (EnterOwner())
        {
            _ = await _context.Brain.Get<IConversation>(key)
                .PostUserMessage(messageText, clientMessageId: clientMessageId)
                .ConfigureAwait(false);
        }
        await _context.IdleAsync().ConfigureAwait(false);
    }

    [Then(@"conversation ""(.*)"" has an assistant reply containing ""(.*)""")]
    public async Task ThenConversationHasAnAssistantReplyContaining(string conversationKey, string expectedText)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedText);

        await _context.IdleAsync().ConfigureAwait(false);
        ConversationState state;
        using (EnterOwner())
        {
            state = await _context.Brain.Get<IConversation>(NormalizeConversationKey(conversationKey)).State().ConfigureAwait(false);
        }
        var matched = state.Entries
            .OfType<Said>()
            .Any(entry => !entry.Deleted
                && entry.By is Participant.Assistant
                && entry.Text.Contains(expectedText, StringComparison.Ordinal));

        if (!matched)
        {
            throw new BddAssertionException(
                $"Expected conversation \"{conversationKey}\" to contain an assistant reply with \"{expectedText}\".");
        }
    }

    [Then(@"memory scope ""(.*)"" contains owner rule ""(.*)""")]
    public async Task ThenMemoryScopeContainsOwnerRule(string scope, string expectedRule)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedRule);

        await _context.IdleAsync().ConfigureAwait(false);
        MemoryRecallPack pack;
        using (EnterOwner())
        {
            pack = await _context.Brain.Get<IMemory>().RecallPack("owner rules", activeScope: scope, limit: 10).ConfigureAwait(false);
        }
        if (!pack.OwnerRules.Any(rule => rule.Body.Contains(expectedRule, StringComparison.Ordinal)))
        {
            var bodies = pack.OwnerRules.Length == 0
                ? "(none)"
                : string.Join(", ", pack.OwnerRules.Select(static r => r.Body));
            throw new BddAssertionException(
                $"Expected memory scope \"{scope}\" to contain owner rule \"{expectedRule}\", but owner rules were: [{bodies}].");
        }
    }

    [Given(@"Linear issue ""(.*)"" is in status ""(.*)""")]
    public async Task GivenLinearIssueIsInStatus(string issueIdentifier, string statusName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(issueIdentifier);
        ArgumentException.ThrowIfNullOrWhiteSpace(statusName);
        EnsureOsTwinsInitialized();

        var normalized = LinearKeys.NormalizeIssueKey(issueIdentifier);
        using (EnterOwner())
        {
            var issue = _context.Brain.Get<ILinearIssue>(normalized);
            var current = await issue.State().ConfigureAwait(false);
            if (!string.Equals(current.Status, statusName, StringComparison.OrdinalIgnoreCase))
            {
                await issue.Transition(statusName).ConfigureAwait(false);
            }
        }
        await _context.IdleAsync().ConfigureAwait(false);
    }

    [When(@"Linear issue ""(.*)"" transitions to ""(.*)""")]
    public async Task WhenLinearIssueTransitionsTo(string issueIdentifier, string statusName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(issueIdentifier);
        ArgumentException.ThrowIfNullOrWhiteSpace(statusName);
        EnsureOsTwinsInitialized();

        var normalized = LinearKeys.NormalizeIssueKey(issueIdentifier);
        using (EnterOwner())
        {
            await _context.Brain.Get<ILinearIssue>(normalized).Transition(statusName).ConfigureAwait(false);
        }
        await _context.IdleAsync().ConfigureAwait(false);
    }

    [Then(@"Linear issue ""(.*)"" is in status ""(.*)""")]
    public async Task ThenLinearIssueIsInStatus(string issueIdentifier, string expectedStatus)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(issueIdentifier);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedStatus);

        await _context.IdleAsync().ConfigureAwait(false);
        var normalized = LinearKeys.NormalizeIssueKey(issueIdentifier);
        IntoChat.OS.Modules.Linear.LinearIssueState state;
        using (EnterOwner())
        {
            state = await _context.Brain.Get<ILinearIssue>(normalized).State().ConfigureAwait(false);
        }
        if (!string.Equals(state.Status, expectedStatus, StringComparison.OrdinalIgnoreCase))
        {
            throw new BddAssertionException(
                $"Expected Linear issue \"{normalized}\" to be in status \"{expectedStatus}\", but actual status was \"{state.Status}\".");
        }
    }

    private void EnsureOptionsConfigured()
    {
        if (_context.Items.ContainsKey("os-twins-options"))
        {
            return;
        }

        _context.Items["os-twins-options"] = true;
        _context.ConfigureOptions(static options =>
        {
            options.DefaultBrain = OwnerBrain;
            options.Services = BuildTestServices();
        });
    }

    private IDisposable EnterOwner()
        => _context.Os.Edge.Enter(_context.Os.Edge.Person("owner", "owner", OwnerBrain));

    private void EnsureOsTwinsInitialized()
    {
        EnsureOptionsConfigured();
        _ = _context.EnsureInitialized("os-twins", os =>
        {
            os.Register(typeof(AIModule).Assembly);
            os.Register(typeof(GitHubModule).Assembly);
            var scope = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));
            _context.TrackDisposable(scope);
        });
    }

    private (long RepositoryId, long InstallationId) EnsureGitHubRepoConnected(string slug)
    {
        if (_context.Items.TryGetValue("github.repos", out var existingObj)
            && existingObj is Dictionary<string, (long RepoId, long InstallId)> map)
        {
            return map.TryGetValue(slug, out var coords) ? coords : SeedRepoConnection(slug, map);
        }

        map = new Dictionary<string, (long RepoId, long InstallId)>(StringComparer.OrdinalIgnoreCase);
        _context.Items["github.repos"] = map;
        return SeedRepoConnection(slug, map);
    }

    private (long RepositoryId, long InstallationId) SeedRepoConnection(
        string slug,
        Dictionary<string, (long RepoId, long InstallId)> map)
    {
        var index = map.Count;
        var repoId = 10_001L + index;
        var installId = 9_001L + index;
        var parts = slug.Split('/', 2, StringSplitOptions.TrimEntries);
        var owner = parts[0];
        var name = parts[1];

        var fakeGitHub = GetFakeGitHub(_context.Os);
        _ = fakeGitHub.Repository(slug, repoId, installId);

        var connKey = index == 0 ? "connection/github/main" : string.Create(CultureInfo.InvariantCulture, $"connection/github/repo-{index}");
        var connId = new NeuronId(OwnerBrain, "github", connKey);
        var connStateJson = JsonSerializer.Serialize(new
        {
            status = "Connected",
            authKind = "app",
            appId = 77L,
            installationId = installId,
            repositoryId = repoId,
            owner,
            name,
            account = slug,
        });
        _context.Os.SeedStoredState(connId, connStateJson);

        var indexKey = $"repo-owner/{owner.ToLowerInvariant()}/{name.ToLowerInvariant()}";
        var indexId = new NeuronId(OwnerBrain, "github.repository-index", indexKey);
        var indexStateJson = JsonSerializer.Serialize(new
        {
            keys = new[] { $"{OwnerBrain.Value}/{connKey}" },
        });
        _context.Os.SeedStoredState(indexId, indexStateJson);

        map[slug] = (repoId, installId);
        return (repoId, installId);
    }

    private static FakeGitHub GetFakeGitHub(TestOS os)
    {
        var integrations = os.Services.GetRequiredService<IModuleIntegrations<GitHubModule>>();
        return integrations as FakeGitHub
            ?? throw new InvalidOperationException("Expected FakeGitHub to be registered as IModuleIntegrations<GitHubModule>.");
    }

    private static ServiceProvider BuildTestServices()
    {
        var services = new ServiceCollection();
        AIModule.ConfigureServices(services, new ConfigurationBuilder().Build());
        services.RemoveAll<IModelInference>();
        services.AddSingleton<IModelInference, DeterministicModelInference>();
        services.RemoveAll<ISecretRedactor>();
        services.AddSingleton<ISecretRedactor>(NoSecretsRedactor.Instance);
        services.TryAddSingleton(TimeProvider.System);

        var fakeSet = new FakeSet().GitHub();
        fakeSet.Apply(services);

        return services.BuildServiceProvider();
    }

    private static string NormalizeConversationKey(string conversationKey)
    {
        var trimmed = conversationKey.Trim();
        return trimmed.StartsWith("conversations/", StringComparison.Ordinal)
            ? trimmed
            : IConversation.KeyOf(ConversationId.Parse(trimmed));
    }

    private static string NormalizeGitHubIssueKey(string issueKey)
    {
        if (!GitHubIssueKey.TryParse(issueKey, out var owner, out var repo, out var number))
        {
            throw new ArgumentException($"Invalid GitHub issue key '{issueKey}'. Expected 'owner/repo#number'.", nameof(issueKey));
        }

        return GitHubIssueKey.Of($"{owner}/{repo}", number);
    }

    [Neuron("bdd.github-issue-prereview")]
    [Reacts(typeof(IGitHubIssue), typeof(GitHubIssueOpened))]
    private sealed class GitHubIssuePreReviewBehaviorNeuron : Neuron
    {
        [On]
        public async Task On(GitHubIssueOpened opened, CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(opened);
            var issueKey = GitHubIssueKey.Of(opened.Repository, opened.Number);
            var issue = Brain.Get<IGitHubIssue>(issueKey);
            await issue.Comment($"Pre-review: checked issue #{opened.Number} ({opened.Title}).", ct).ConfigureAwait(true);
        }
    }

    private sealed class NoSecretsRedactor : ISecretRedactor
    {
        public static NoSecretsRedactor Instance { get; } = new();

        public ValueTask<string?> Redact(string? text, CancellationToken cancellationToken)
            => ValueTask.FromResult(text);

        public ValueTask<int> TailLength(CancellationToken cancellationToken)
            => ValueTask.FromResult(0);
    }

    private sealed class DeterministicModelInference : IModelInference
    {
        public bool HasProfile(string name) => false;

        public Task<ModelDescriptor> Describe(
            ModelSelection? selection,
            ModelId? model,
            CancellationToken cancellationToken,
            string? brainId)
            => Task.FromResult(new ModelDescriptor(
                "deterministic",
                model?.Value ?? "echo",
                null,
                "1",
                CapabilitySupport.Supported,
                CapabilitySupport.Unsupported,
                CapabilitySupport.Supported));

        public Task<InferenceResult> Generate(
            InferenceRequest request,
            ModelId? model,
            CancellationToken cancellationToken,
            string? brainId)
        {
            var prompt = LastUserPrompt(request);
            return Task.FromResult(new InferenceResult(
                [new AiMessage("assistant", [new AiText($"Echo: {prompt}")])],
                "stop",
                new InferenceUsage(1, 1, 2),
                "resp-1",
                model?.Value ?? "echo"));
        }

        public async IAsyncEnumerable<InferenceUpdate> GenerateStreaming(
            InferenceRequest request,
            ModelId? model,
            [EnumeratorCancellation] CancellationToken cancellationToken,
            string? brainId)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _ = brainId;
            var prompt = LastUserPrompt(request);
            yield return new InferenceUpdate("assistant", [new AiText("Echo: ")], null, null, "resp-1", Model: model?.Value ?? "echo");
            await Task.Yield();
            yield return new InferenceUpdate("assistant", [new AiText(prompt)], "stop", null, "resp-1", Model: model?.Value ?? "echo");
        }

        private static string LastUserPrompt(InferenceRequest request)
        {
            for (var i = request.Messages.Count - 1; i >= 0; i--)
            {
                var msg = request.Messages[i];
                if (!string.Equals(msg.Role, "user", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var text = string.Join(string.Empty, msg.Content.OfType<AiText>().Select(static t => t.Text));
                if (!string.IsNullOrEmpty(text))
                {
                    return text;
                }
            }

            return string.Empty;
        }
    }
}
