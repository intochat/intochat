using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.Testing.Bdd;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Modules.Google.Gmail;
using IntoChat.OS.Modules.Microsoft.GitHub;
using IntoChat.OS.Modules.Microsoft.GitHub.Signals;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Modules.Tools;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Apps.Creator;

/// <summary>
/// <see cref="ISkillVerifier"/> adapter over <see cref="CreatorBehaviorVerifier"/> so both Ino self-programming
/// (<see cref="ISkill.Evolve"/>) and CreatorApp share the same in-memory <c>InMemoryFeatureRunner</c> + <c>TestOS</c>
/// verification pipeline across AI, GitHub, Roslyn, Work, and Gmail twins.
/// </summary>
public sealed partial class CreatorSkillVerifier : ISkillVerifier
{
    private readonly ILogger _logger;
    private readonly IntoChat.OS.Sandbox.Wire.IRoslynSandboxBridge? _roslynBridge;

    public CreatorSkillVerifier() : this(null, null) { }

    public CreatorSkillVerifier(ILogger<CreatorSkillVerifier>? logger) : this(logger, null) { }

    [ActivatorUtilitiesConstructor]
    public CreatorSkillVerifier(
        ILogger<CreatorSkillVerifier>? logger = null,
        IntoChat.OS.Sandbox.Wire.IRoslynSandboxBridge? roslynBridge = null)
    {
        _logger = (ILogger?)logger ?? NullLogger<CreatorSkillVerifier>.Instance;
        _roslynBridge = roslynBridge;
    }

    public async Task<SkillVerificationReport> VerifyAsync(
        string skillId,
        string csharpSource,
        string featureText,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(skillId);
        var trimmedId = skillId.Trim();
        var source = csharpSource ?? string.Empty;
        var summary = CreatorStateSpaceInspector.AnalyzeBehaviorSource(trimmedId, source);
        var sha = CreatorBehaviorCatalog.ComputeSha256(source);
        var isValid = !string.IsNullOrWhiteSpace(source);
        var caps = new BehaviorCapabilities(
            trimmedId,
            sha,
            [.. summary.Capabilities],
            [.. summary.Triggers],
            [],
            isValid,
            isValid ? [] : ["Behavior script source cannot be empty."]);

        var report = await CreatorBehaviorVerifier.RunAsync(
            trimmedId,
            featureText ?? string.Empty,
            source,
            caps,
            ct,
            _logger,
            _roslynBridge).ConfigureAwait(false);

        return new SkillVerificationReport(
            SkillId: report.ScriptId,
            FeatureName: report.FeatureName,
            Passed: report.Passed,
            TotalScenarios: report.TotalCount,
            PassedScenarios: report.PassedCount,
            FailedScenarios: report.FailedCount,
            ElapsedMs: report.ElapsedMs,
            Summary: report.Summary,
            Scenarios: report.Scenarios.Select(static s => new SkillScenarioVerification(
                s.ScenarioName,
                s.Passed,
                s.ElapsedMs,
                s.FailureMessage,
                s.CausalTrace)).ToArray());
    }
}

internal static partial class CreatorTwinScenarioBindings
{
    private const string ScenarioTwinStateKey = "creator-scenario-twin-state";

    private sealed partial record ScenarioTriggerPrOpened(string PrKey, string EventId) : Signal;

    private sealed partial record ScenarioTriggerGmailWakeup(string Mailbox, string HistoryId) : Signal;

    internal static void ConfigureTwinServices(IServiceCollection services, IConfiguration config)
    {
        RoslynModule.ConfigureServices(services, config);
    }

    internal static void RegisterDomainTwinSteps(
        InMemoryFeatureRunner runner,
        string scriptId,
        string csharpSource,
        ILogger? logger = null)
    {
        var log = logger ?? NullLogger.Instance;
        runner.ConfigureTestOS(options =>
        {
            var baseServices = options.Services;
            options.Services = new ScenarioIsolatedServiceProvider(baseServices);
        });

        runner.RegisterGiven(
            @"GitHub pull request ""(.*)"" exists titled ""(.*)"" with C# file ""(.*)"":?",
            async (ctx, args, token) =>
            {
                var prKey = args[0].Trim();
                var title = args[1];
                var relPath = args[2].Trim();
                var fileCode = ctx.Items.TryGetValue("__last_docstring__", out var ds) && ds is string s ? s : string.Empty;
                await SeedScenarioPullRequestWithCodeAsync(ctx, scriptId, csharpSource, prKey, title, relPath, fileCode, log, token).ConfigureAwait(false);
            });

        runner.RegisterGiven(
            @"GitHub pull request ""(.*)"" exists titled ""(.*)"" with file ""(.*)"" containing ""(.*)""",
            (ctx, args, token) =>
                SeedScenarioPullRequestWithCodeAsync(ctx, scriptId, csharpSource, args[0].Trim(), args[1], args[2].Trim(), args[3], log, token));

        runner.RegisterWhen(
            @"GitHub pull request ""(.*)"" is opened with event ""(.*)""",
            async (ctx, args, token) =>
            {
                var prKey = args[0].Trim();
                var eventId = args[1].Trim();
                await CreatorBehaviorVerifier.EnsureBehaviorsMountedAsync(ctx, scriptId, csharpSource, includeCompanionDefaults: false, token).ConfigureAwait(false);
                using (CreatorBehaviorVerifier.EnterOwner(ctx))
                {
                    _ = await ctx.Brain.Get<IGitHubPullRequest>(prKey).State(token).ConfigureAwait(false);
                    await ctx.Brain.Publish(new ScenarioTriggerPrOpened(prKey, eventId), token).ConfigureAwait(false);
                }

                await ctx.IdleAsync().ConfigureAwait(false);
            });

        runner.RegisterThen(
            @"GitHub pull request ""(.*)"" has review verdict ""(.*)"" containing ""(.*)""",
            async (ctx, args, token) =>
            {
                var prKey = args[0].Trim();
                var expectedVerdict = Enum.Parse<GitHubReviewVerdict>(args[1].Trim(), ignoreCase: true);
                var expectedText = args[2];
                GitHubPrState? lastState = null;

                var matched = await CreatorBehaviorVerifier.WaitUntilOrSettledAsync(ctx, async () =>
                {
                    using (CreatorBehaviorVerifier.EnterOwner(ctx))
                    {
                        lastState = await ctx.Brain.Get<IGitHubPullRequest>(prKey).State(token).ConfigureAwait(false);
                    }

                    var twinState = GetOrInitTwinScenarioState(ctx);
                    var inlineMatch = twinState.InlineComments.TryGetValue(prKey, out var inlines)
                        && inlines.Any(c => c.Body.Contains(expectedText, StringComparison.Ordinal));

                    return lastState.Reviews.Any(r =>
                        r.Verdict == expectedVerdict
                        && (r.Body.Contains(expectedText, StringComparison.Ordinal) || inlineMatch));
                }, token).ConfigureAwait(false);

                if (!matched)
                {
                    var twinState = GetOrInitTwinScenarioState(ctx);
                    var inlinesDesc = twinState.InlineComments.TryGetValue(prKey, out var inl) && inl.Length > 0
                        ? string.Join(" ; ", inl.Select(static c => $"{c.Path}:{c.Line}={c.Body}"))
                        : "(no inlines)";
                    var observed = lastState is null || lastState.Reviews.Length == 0
                        ? "(no reviews)"
                        : string.Join(" | ", lastState.Reviews.Select(static r => $"{r.Verdict}: {r.Body}"));
                    throw new BddAssertionException(
                        $"Expected PR '{prKey}' to have '{expectedVerdict}' review containing \"{expectedText}\", but observed: [{observed}] inlines: [{inlinesDesc}].");
                }
            });

        runner.RegisterGiven(
            @"Gmail mailbox ""(.*)"" is connected",
            (ctx, args, token) => SeedScenarioGmailMailboxAsync(ctx, scriptId, csharpSource, args[0].Trim(), token));

        runner.RegisterWhen(
            @"Gmail mailbox ""(.*)"" receives mail wakeup ""(.*)""",
            async (ctx, args, token) =>
            {
                var mailbox = args[0].Trim().ToLowerInvariant();
                var historyId = args[1].Trim();
                await CreatorBehaviorVerifier.EnsureBehaviorsMountedAsync(ctx, scriptId, csharpSource, includeCompanionDefaults: false, token).ConfigureAwait(false);
                using (CreatorBehaviorVerifier.EnterOwner(ctx))
                {
                    _ = await ctx.Brain.Get<IGmail>(mailbox).Tools(token).ConfigureAwait(false);
                    await ctx.Brain.Publish(new ScenarioTriggerGmailWakeup(mailbox, historyId), token).ConfigureAwait(false);
                }

                await ctx.IdleAsync().ConfigureAwait(false);
            });

        runner.RegisterThen(
            @"Gmail mailbox ""(.*)"" has (\d+) created drafts",
            async (ctx, args, token) =>
            {
                var mailbox = args[0].Trim().ToLowerInvariant();
                var expectedCount = int.Parse(args[1], CultureInfo.InvariantCulture);
                var twinState = GetOrInitTwinScenarioState(ctx);
                var matched = await CreatorBehaviorVerifier.WaitUntilOrSettledAsync(
                    ctx,
                    () => Task.FromResult(twinState.GetDraftCount(mailbox) == expectedCount),
                    token).ConfigureAwait(false);

                if (!matched)
                {
                    throw new BddAssertionException(
                        $"Expected Gmail mailbox '{mailbox}' to have {expectedCount} created drafts, but observed {twinState.GetDraftCount(mailbox)}.");
                }
            });
    }

    private static async Task SeedScenarioPullRequestWithCodeAsync(
        TestOsBddContext ctx,
        string scriptId,
        string csharpSource,
        string prKey,
        string title,
        string relPath,
        string code,
        ILogger logger,
        CancellationToken ct)
    {
        EnsureTwinNeuronsRegistered(ctx);
        if (!GitHubPullRequestKey.TryParse(prKey, out var owner, out var repo, out var number))
        {
            throw new BddAssertionException($"Invalid GitHub PR key '{prKey}'. Expected 'owner/repo#number'.");
        }

        var slug = $"{owner}/{repo}";
        var twinState = GetOrInitTwinScenarioState(ctx);

        var tempDir = Path.Combine(Path.GetTempPath(), "intochat-skill-verify-" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(tempDir);
        ctx.TrackDisposable(new TempDirectoryCleaner(tempDir, logger));

        var fullFilePath = Path.Combine(tempDir, relPath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(fullFilePath)!);
        await File.WriteAllTextAsync(fullFilePath, code, Encoding.UTF8, ct).ConfigureAwait(false);

        using (CreatorBehaviorVerifier.EnterOwner(ctx))
        {
            _ = await ctx.Brain.Get<IRoslyn>(slug).Open(new OpenWorkspace(tempDir)).ConfigureAwait(false);
        }

        var patch = BuildUnifiedAddPatch(code);
        twinState.Diffs[prKey] =
            $"Repository: {slug} (id 1001)\nPull request: #{number}\nHead: 1111111111111111111111111111111111111111\nBase: 0000000000000000000000000000000000000000\n--- File: {relPath}\n{patch}";

        var now = ctx.Clock.GetUtcNow();
        twinState.PullRequests[prKey] = new GitHubPrState
        {
            RepositoryId = 1001,
            Repository = slug,
            Number = number,
            Title = title,
            Body = $"Changes in {relPath}",
            FencedBody = $"Changes in {relPath}",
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

        await CreatorBehaviorVerifier.EnsureBehaviorsMountedAsync(ctx, scriptId, csharpSource, includeCompanionDefaults: false, ct).ConfigureAwait(false);
    }

    private static async Task SeedScenarioGmailMailboxAsync(
        TestOsBddContext ctx,
        string scriptId,
        string csharpSource,
        string mailbox,
        CancellationToken ct)
    {
        EnsureTwinNeuronsRegistered(ctx);
        var twinState = GetOrInitTwinScenarioState(ctx);
        twinState.ConnectedMailboxes.Add(mailbox.ToLowerInvariant());
        await CreatorBehaviorVerifier.EnsureBehaviorsMountedAsync(ctx, scriptId, csharpSource, includeCompanionDefaults: false, ct).ConfigureAwait(false);
    }

    private static void EnsureTwinNeuronsRegistered(TestOsBddContext ctx)
    {
        _ = GetOrInitTwinScenarioState(ctx);
        ctx.EnsureInitialized("creator-domain-twins", os =>
        {
            os.Register(typeof(RoslynModule).Assembly);
            os.Register<ScenarioGitHubRepoTwinNeuron>("github.repo");
            os.Register<ScenarioGitHubPrTwinNeuron>("github.pr");
            os.Register<ScenarioGmailTwinNeuron>("gmail");
        });
    }

    private static ScenarioTwinState GetOrInitTwinScenarioState(TestOsBddContext ctx)
    {
        if (ctx.Items.TryGetValue(ScenarioTwinStateKey, out var existing) && existing is ScenarioTwinState typed)
        {
            return typed;
        }

        var resolved = ctx.Os.Services.GetService<ScenarioTwinState>() ?? new ScenarioTwinState();
        ctx.Items[ScenarioTwinStateKey] = resolved;
        return resolved;
    }

    private static string BuildUnifiedAddPatch(string code)
    {
        var lines = code.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"@@ -0,0 +1,{lines.Length} @@");
        foreach (var line in lines)
        {
            sb.Append('+').AppendLine(line);
        }

        return sb.ToString();
    }

    private sealed partial class ScenarioIsolatedServiceProvider(IServiceProvider? inner) : IServiceProvider
    {
        private readonly ScenarioTwinState _state = new();

        public object? GetService(Type serviceType)
            => serviceType == typeof(ScenarioTwinState)
                ? _state
                : inner?.GetService(serviceType);
    }

    private sealed partial class TempDirectoryCleaner(string path, ILogger logger) : IDisposable
    {
        public void Dispose()
        {
            try
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, recursive: true);
                }
            }
            catch (IOException error)
            {
                Warn_cleaning_temporary_Roslyn_verificati(logger, error);
            }
            catch (UnauthorizedAccessException error)
            {
                Warn_cleaning_temporary_Roslyn_verificati(logger, error);
            }
        }
    }

    private sealed partial class ScenarioTwinState
    {
        public ConcurrentDictionary<string, GitHubPrState> PullRequests { get; } = new(StringComparer.OrdinalIgnoreCase);
        public ConcurrentDictionary<string, string> Diffs { get; } = new(StringComparer.OrdinalIgnoreCase);
        public ConcurrentDictionary<string, GitHubInlineComment[]> InlineComments { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> ConnectedMailboxes { get; } = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, int> _draftCounts = new(StringComparer.OrdinalIgnoreCase);
        private long _nextId = 100;

        public long NextId() => Interlocked.Increment(ref _nextId);

        public int IncrementDraftCount(string mailbox) => _draftCounts.AddOrUpdate(mailbox, 1, static (_, c) => c + 1);

        public int GetDraftCount(string mailbox) => _draftCounts.GetValueOrDefault(mailbox, 0);
    }

    private sealed partial class ScenarioGitHubRepoTwinNeuron : Neuron, IGitHubRepo
    {
        public Task<GitHubRepoState> State(CancellationToken ct = default)
        {
            var parts = Id.Key.Split('/', 2);
            var owner = parts.Length > 0 ? parts[0] : "intochat";
            var name = parts.Length > 1 ? parts[1] : "intochat";
            return Task.FromResult(new GitHubRepoState
            {
                RepositoryId = 1001,
                Owner = owner,
                Name = name,
                DefaultBranch = "main",
                Connected = true,
            });
        }

        public Task<GitHubIssueSummary[]> OpenIssues(string? label = null, string? assignee = null, CancellationToken ct = default)
            => Task.FromResult<GitHubIssueSummary[]>([]);

        public Task<GitHubPrSummary[]> OpenPullRequests(string? baseBranch = null, CancellationToken ct = default)
            => Task.FromResult<GitHubPrSummary[]>([]);

        public Task<GitHubIssueSummary> CreateIssue(string title, string body = "", string[]? labels = null, string[]? assignees = null, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<GitHubPrSummary> CreatePullRequest(string title, string head, string baseBranch = "main", string body = "", bool draft = false, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task PushBranch(string branch, string expectedCommitSha, CancellationToken ct = default)
            => Task.CompletedTask;
    }

    private sealed partial class ScenarioGitHubPrTwinNeuron(ScenarioTwinState state) : Neuron, IGitHubPullRequest
    {
        protected override Task OnActivate(CancellationToken cancellationToken)
            => Context.Wires.EnsureBrainWide(typeof(ScenarioTriggerPrOpened));

        [On]
        public async Task OnScenarioTrigger(ScenarioTriggerPrOpened trigger)
        {
            if (!string.Equals(trigger.PrKey, Id.Key, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (!state.PullRequests.TryGetValue(Id.Key, out var pr))
            {
                throw new InvalidOperationException($"Scenario PR '{Id.Key}' is not seeded.");
            }

            await Publish(new GitHubPrOpened(pr.Repository, pr.Number, pr.Title, pr.Url, pr.HeadSha, pr.BaseBranch, pr.Author, pr.IsDraft, trigger.EventId)).ConfigureAwait(true);
        }

        public Task<GitHubPrState> State(CancellationToken ct = default)
            => Task.FromResult(state.PullRequests.TryGetValue(Id.Key, out var pr) ? pr : new GitHubPrState { Repository = Id.Key });

        public Task<string> Diff(CancellationToken ct = default)
            => Task.FromResult(state.Diffs.GetValueOrDefault(Id.Key, string.Empty));

        public Task<GitHubComment> Comment(string body, CancellationToken ct = default)
        {
            var commentId = state.NextId();
            var comment = new GitHubComment(commentId, "ino", body, body, string.Empty, Context.Time.GetUtcNow());
            if (state.PullRequests.TryGetValue(Id.Key, out var pr))
            {
                state.PullRequests[Id.Key] = pr with { Comments = [.. pr.Comments, comment] };
            }

            return Task.FromResult(comment);
        }

        public Task ReplyToReviewComment(long commentId, string body, CancellationToken ct = default)
            => Task.CompletedTask;

        public async Task<GitHubReview> SubmitReview(
            GitHubReviewVerdict verdict,
            string body,
            GitHubInlineComment[]? comments = null,
            CancellationToken ct = default)
        {
            var inlines = comments ?? [];
            state.InlineComments[Id.Key] = inlines;
            var reviewId = state.NextId();
            var combinedBody = inlines.Length == 0
                ? body
                : $"{body}\n" + string.Join('\n', inlines.Select(static c => $"{c.Path}:{c.Line} {c.Body}"));
            var pr = state.PullRequests.GetValueOrDefault(Id.Key) ?? new GitHubPrState { Repository = "intochat/intochat", Number = 1, HeadSha = "head" };
            var review = new GitHubReview(
                reviewId,
                "ino-reviewer",
                verdict,
                combinedBody,
                combinedBody,
                pr.HeadSha,
                Context.Time.GetUtcNow(),
                $"{pr.Url}#pullrequestreview-{reviewId}");
            state.PullRequests[Id.Key] = pr with { Reviews = [.. pr.Reviews, review] };
            await Publish(new GitHubPrReviewed(pr.Repository, pr.Number, reviewId, verdict, "ino-reviewer", pr.HeadSha, pr.Title, pr.Url, $"rev-{reviewId}")).ConfigureAwait(true);
            return review;
        }

        public Task MarkReadyForReview(CancellationToken ct = default) => Task.CompletedTask;

        public Task Merge(GitHubMergeMethod method = GitHubMergeMethod.Squash, string? expectedHeadSha = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task Close(CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed partial class ScenarioGmailTwinNeuron(ScenarioTwinState state) : Neuron, IGmail
    {
        protected override Task OnActivate(CancellationToken cancellationToken)
            => Context.Wires.EnsureBrainWide(typeof(ScenarioTriggerGmailWakeup));

        [On]
        public async Task OnScenarioTrigger(ScenarioTriggerGmailWakeup trigger)
        {
            if (!string.Equals(trigger.Mailbox, Id.Key, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            await Publish(new MailReceived(Id.Key, trigger.HistoryId)).ConfigureAwait(true);
        }

        public Task<ToolSet> Tools(CancellationToken ct = default) => Task.FromResult(new ToolSet("Gmail", []));

        public Task<ToolResult> Run(string tool, string arguments, CancellationToken ct = default)
            => Task.FromResult(new ToolResult(false, "{}", []));

        public Task<GmailInboxResult> ReadInbox(GmailInboxRequest request, CancellationToken ct = default)
        {
            var summary = new GmailMessageSummary("msg-1", "thr-1", "customer@example.com", "Billing question", Context.Time.GetUtcNow(), "Can you check my invoice?", true);
            return Task.FromResult(GmailInboxResult.FromValue(new GmailInboxPage([summary], null, [])));
        }

        public Task<GmailMessageResult> ReadMessage(GmailMessageRequest request, CancellationToken ct = default)
        {
            var summary = new GmailMessageSummary(request.MessageId, "thr-1", "customer@example.com", "Billing question", Context.Time.GetUtcNow(), "Can you check my invoice?", true);
            return Task.FromResult(GmailMessageResult.FromValue(new GmailMessage(summary, [Id.Key], [], "Can you check my invoice?", null, false, [], false)));
        }

        public Task<GmailDraftPreviewResult> PreviewDraft(GmailDraftRequest request, CancellationToken ct = default)
        {
            var prepared = new GmailPreparedDraft(Guid.NewGuid().ToString("N"), [.. request.To], [.. request.Cc], [.. request.Bcc], request.Subject, request.Body, Context.Time.GetUtcNow().AddMinutes(10));
            return Task.FromResult(GmailDraftPreviewResult.FromValue(prepared));
        }

        public Task<GmailDraftCreationResult> CreateDraft(GmailCreateDraftRequest request, CancellationToken ct = default)
        {
            var count = state.IncrementDraftCount(Id.Key);
            var now = Context.Time.GetUtcNow();
            var op = new GmailDraftOperation(
                request.RequestId,
                request.PreviewId,
                Id.Key,
                GmailDraftOperationStatus.Completed,
                $"draft-{count}",
                null,
                now,
                now,
                now.AddDays(1),
                new GmailDraftAccounting("trace-1", "inv-1", GmailAccountingStatus.Settled));
            return Task.FromResult(GmailDraftCreationResult.FromValue(op));
        }

        public Task<GmailDraftOperationResult> GetDraftOperation(GmailDraftOperationRequest request, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "cleaning temporary Roslyn verification directory")]
    private static partial void Warn_cleaning_temporary_Roslyn_verificati(ILogger logger, Exception exception);
}
