using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using DigitalBrain;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Kernel;
using DigitalBrain.Testing;
using DigitalBrain.Testing.Bdd;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Primitives;

namespace IntoChat.OS.Apps.Creator;

/// <summary>
/// Real Gherkin <c>.feature</c> parser and scenario verifier for Creator v2 powered by
/// <see cref="InMemoryFeatureRunner"/>, <see cref="TestOS"/>, <see cref="IBehaviorHost"/>,
/// and <see cref="AIModule"/>.
/// </summary>
public static class CreatorBehaviorVerifier
{
    private static readonly BrainId OwnerBrain = new("owner");

    public static GherkinFeature ParseFeature(string? featureText)
        => string.IsNullOrWhiteSpace(featureText)
            ? new GherkinFeature("Untitled Feature", [], [])
            : InMemoryFeatureRunner.Parse(featureText);

    public static async Task<CreatorScenarioRunReport> RunAsync(
        string scriptId,
        string featureText,
        string csharpSource,
        BehaviorCapabilities capabilities,
        CancellationToken ct = default,
        ILogger? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptId);
        ArgumentNullException.ThrowIfNull(capabilities);

        var totalWatch = Stopwatch.StartNew();
        var parsed = ParseFeature(featureText);

        if (parsed.Scenarios.Count == 0)
        {
            totalWatch.Stop();
            const string error = "No Gherkin Scenario blocks were found in the .feature specification.";
            var synthetic = new CreatorScenarioResult(
                "Specification validation",
                Passed: false,
                ElapsedMs: Math.Round(totalWatch.Elapsed.TotalMilliseconds, 2),
                FailureMessage: error,
                Steps: [new CreatorStepResult("Given", "a valid .feature specification", 1, false, 0, error)],
                CausalTrace: []);
            return new CreatorScenarioRunReport(
                scriptId,
                parsed.Name,
                Passed: false,
                TotalCount: 1,
                PassedCount: 0,
                FailedCount: 1,
                ElapsedMs: synthetic.ElapsedMs,
                Summary: $"✗ Specification validation ({error})",
                Scenarios: [synthetic]);
        }

        if (!capabilities.IsValid)
        {
            totalWatch.Stop();
            var compileFailure = capabilities.ValidationErrors.Length > 0
                ? string.Join("; ", capabilities.ValidationErrors)
                : "Behavior script failed Roslyn/sandbox compilation.";

            var failedScenarios = parsed.Scenarios.Select(sc => new CreatorScenarioResult(
                sc.Name,
                Passed: false,
                ElapsedMs: 0,
                FailureMessage: compileFailure,
                Steps: [.. sc.Steps.Select(s => new CreatorStepResult(s.Keyword, s.Text, s.LineNumber, false, 0, compileFailure))],
                CausalTrace: [])).ToArray();

            return new CreatorScenarioRunReport(
                scriptId,
                parsed.Name,
                Passed: false,
                TotalCount: failedScenarios.Length,
                PassedCount: 0,
                FailedCount: failedScenarios.Length,
                ElapsedMs: Math.Round(totalWatch.Elapsed.TotalMilliseconds, 2),
                Summary: string.Join('\n', failedScenarios.Select(s => $"✗ {s.ScenarioName}: {s.FailureMessage}")),
                Scenarios: failedScenarios);
        }

        var runner = BuildRunner(scriptId, csharpSource ?? string.Empty, capabilities, logger);
        var runResult = await runner.RunAsync(parsed, ct).ConfigureAwait(false);
        totalWatch.Stop();

        var scenarioResults = runResult.Scenarios.Select(sc =>
        {
            var steps = sc.Steps.Select(step => new CreatorStepResult(
                step.Step.Keyword,
                step.Step.Text,
                step.Step.LineNumber,
                step.Passed,
                Math.Round(step.Elapsed.TotalMilliseconds, 2),
                step.FailureMessage)).ToArray();

            var trace = sc.JournaledSignals is { Count: > 0 } signals
                ? signals.Select(static s => $"signal:{s}").ToArray()
                : [];

            return new CreatorScenarioResult(
                sc.ScenarioName,
                sc.Passed,
                Math.Round(sc.Elapsed.TotalMilliseconds, 2),
                sc.FailureMessage,
                steps,
                trace);
        }).ToArray();

        var passedCount = scenarioResults.Count(static s => s.Passed);
        var failedCount = scenarioResults.Length - passedCount;
        var summary = string.Join('\n', scenarioResults.Select(r => r.Passed
            ? string.Create(CultureInfo.InvariantCulture, $"✓ {r.ScenarioName} ({r.ElapsedMs:0.0}ms)")
            : string.Create(CultureInfo.InvariantCulture, $"✗ {r.ScenarioName}: {r.FailureMessage}")));

        return new CreatorScenarioRunReport(
            ScriptId: scriptId,
            FeatureName: runResult.FeatureName,
            Passed: runResult.Passed,
            TotalCount: scenarioResults.Length,
            PassedCount: passedCount,
            FailedCount: failedCount,
            ElapsedMs: Math.Round(totalWatch.Elapsed.TotalMilliseconds, 2),
            Summary: summary,
            Scenarios: scenarioResults);
    }

    private static InMemoryFeatureRunner BuildRunner(
        string scriptId,
        string csharpSource,
        BehaviorCapabilities capabilities,
        ILogger? logger = null)
    {
        var messageSequence = 0;
        var runner = new InMemoryFeatureRunner()
            .ConfigureTestOS(options =>
            {
                options.DefaultBrain = OwnerBrain;
                var provider = BuildScenarioServices();
                options.Services = provider;
            });

        runner.RegisterGiven(
            @"Default Ino behaviors are active",
            (ctx, _, token) => EnsureBehaviorsMountedAsync(ctx, scriptId, csharpSource, includeCompanionDefaults: true, token));

        runner.RegisterWhen(
            @"user posts ""(.*)"" in conversation ""(.*)""",
            async (ctx, args, token) =>
            {
                var messageText = args[0];
                var convKey = NormalizeConversationKey(args[1]);
                await EnsureBehaviorsMountedAsync(ctx, scriptId, csharpSource, includeCompanionDefaults: false, token).ConfigureAwait(false);
                var clientMessageId = string.Create(CultureInfo.InvariantCulture, $"creator-bdd-{Interlocked.Increment(ref messageSequence)}");
                using (EnterOwner(ctx))
                {
                    _ = await ctx.Brain.Get<IConversation>(convKey)
                        .PostUserMessage(messageText, clientMessageId: clientMessageId, ct: token)
                        .ConfigureAwait(false);
                }

                await ctx.IdleAsync().ConfigureAwait(false);
            });

        runner.RegisterWhen(
            @"DirectAssistantReplyRequested is published for ""(.*)"" in conversation ""(.*)""",
            async (ctx, args, token) =>
            {
                var text = args[0];
                var convId = ParseConversationId(args[1]);
                var convKey = IConversation.KeyOf(convId);
                await EnsureBehaviorsMountedAsync(ctx, scriptId, csharpSource, includeCompanionDefaults: false, token).ConfigureAwait(false);
                using (EnterOwner(ctx))
                {
                    await ctx.Brain.Publish(
                        new DirectAssistantReplyRequested(
                            convId,
                            EntryIds.Post(string.Create(CultureInfo.InvariantCulture, $"req-{Interlocked.Increment(ref messageSequence)}")),
                            text,
                            "You are Ino, the helpful assistant in IntoChat.",
                            ConversationKey: convKey),
                        token).ConfigureAwait(false);
                }

                await ctx.IdleAsync().ConfigureAwait(false);
            });

        runner.RegisterWhen(
            @"AssistantReplyPosted is published with ""(.*)"" in conversation ""(.*)""",
            async (ctx, args, token) =>
            {
                var text = args[0];
                var convId = ParseConversationId(args[1]);
                await EnsureBehaviorsMountedAsync(ctx, scriptId, csharpSource, includeCompanionDefaults: false, token).ConfigureAwait(false);
                using (EnterOwner(ctx))
                {
                    await ctx.Brain.Publish(
                        new AssistantReplyPosted(
                            convId,
                            EntryIds.Reply(string.Create(CultureInfo.InvariantCulture, $"run-{Interlocked.Increment(ref messageSequence)}")),
                            string.Create(CultureInfo.InvariantCulture, $"reply-{messageSequence}"),
                            "ino",
                            text,
                            1L),
                        token).ConfigureAwait(false);
                }

                await ctx.IdleAsync().ConfigureAwait(false);
            });

        runner.RegisterThen(
            @"memory scope ""(.*)"" contains owner rule ""(.*)""",
            async (ctx, args, token) =>
            {
                var scope = args[0];
                var expectedRule = args[1];
                MemoryRecallPack? lastPack = null;

                var matched = await WaitUntilOrSettledAsync(ctx, async () =>
                {
                    using (EnterOwner(ctx))
                    {
                        lastPack = await ctx.Brain.Get<IMemory>()
                            .RecallPack("owner rules", activeScope: scope, limit: 10)
                            .ConfigureAwait(false);
                    }
                    return lastPack.OwnerRules.Any(r => r.Body.Contains(expectedRule, StringComparison.Ordinal));
                }, token).ConfigureAwait(false);

                if (!matched)
                {
                    var bodies = lastPack is null || lastPack.OwnerRules.Length == 0
                        ? "(none)"
                        : string.Join(", ", lastPack.OwnerRules.Select(static r => r.Body));
                    throw new BddAssertionException(
                        $"Expected memory scope \"{scope}\" to contain owner rule \"{expectedRule}\", but owner rules were: [{bodies}].");
                }
            });

        runner.RegisterThen(
            @"conversation ""(.*)"" has an assistant reply containing ""(.*)""",
            async (ctx, args, token) =>
            {
                var convName = args[0];
                var convKey = NormalizeConversationKey(convName);
                var expectedText = args[1];
                ConversationState? lastState = null;

                var matched = await WaitUntilOrSettledAsync(ctx, async () =>
                {
                    using (EnterOwner(ctx))
                    {
                        lastState = await ctx.Brain.Get<IConversation>(convKey).State(token).ConfigureAwait(false);
                    }
                    return lastState.Entries.OfType<Said>().Any(entry =>
                        !entry.Deleted
                        && entry.By is Participant.Assistant
                        && entry.Text.Contains(expectedText, StringComparison.Ordinal));
                }, token).ConfigureAwait(false);

                if (!matched)
                {
                    var replies = lastState?.Entries.OfType<Said>().Where(e => e.By is Participant.Assistant).Select(e => e.Text).ToArray() ?? [];
                    var actual = replies.Length == 0 ? "(none)" : string.Join(" | ", replies);
                    throw new BddAssertionException(
                        $"Expected conversation \"{convName}\" to contain an assistant reply with \"{expectedText}\", but observed: [{actual}].");
                }
            });

        runner.RegisterThen(
            @"signal ""(.*)"" is journaled",
            async (ctx, args, token) =>
            {
                var signalAlias = args[0];
                IReadOnlyList<JournaledSignal> lastSignals = [];

                var matched = await WaitUntilOrSettledAsync(ctx, async () =>
                {
                    lastSignals = await ctx.ReadJournaledSignalsAsync(ct: token).ConfigureAwait(false);
                    return lastSignals.Any(entry => TestOsBddContext.SignalMatches(entry.Signal, signalAlias));
                }, token).ConfigureAwait(false);

                if (!matched)
                {
                    var observed = lastSignals.Count == 0
                        ? "(none)"
                        : string.Join(", ", lastSignals.Select(static s => TestOsBddContext.SignalAliasOf(s.Signal)).Distinct(StringComparer.Ordinal));
                    throw new BddAssertionException(
                        $"Expected signal \"{signalAlias}\" to be journaled, but observed signals were: [{observed}].");
                }
            });

        runner.RegisterThen(
            @"memory contains episode ""(.*)""",
            async (ctx, args, token) =>
            {
                var expected = args[0];
                MemorySnapshot? lastSnap = null;

                var matched = await WaitUntilOrSettledAsync(ctx, async () =>
                {
                    using (EnterOwner(ctx))
                    {
                        lastSnap = await ctx.Brain.Get<IMemory>().Read().ConfigureAwait(false);
                    }
                    return lastSnap.Episodes.Any(e => e.Summary.Contains(expected, StringComparison.Ordinal));
                }, token).ConfigureAwait(false);

                if (!matched)
                {
                    var summaries = lastSnap is null || lastSnap.Episodes.Length == 0
                        ? "(none)"
                        : string.Join(", ", lastSnap.Episodes.Select(static e => e.Summary));
                    throw new BddAssertionException(
                        $"Expected memory to contain episode \"{expected}\", but episodes were: [{summaries}].");
                }
            });

        runner.RegisterThen(
            @"memory contains fact ""(.*)""",
            async (ctx, args, token) =>
            {
                var expected = args[0];
                MemorySnapshot? lastSnap = null;

                var matched = await WaitUntilOrSettledAsync(ctx, async () =>
                {
                    using (EnterOwner(ctx))
                    {
                        lastSnap = await ctx.Brain.Get<IMemory>().Read().ConfigureAwait(false);
                    }
                    return lastSnap.Facts.Any(f => f.Text.Contains(expected, StringComparison.Ordinal));
                }, token).ConfigureAwait(false);

                if (!matched)
                {
                    var facts = lastSnap is null || lastSnap.Facts.Length == 0
                        ? "(none)"
                        : string.Join(", ", lastSnap.Facts.Select(static f => f.Text));
                    throw new BddAssertionException(
                        $"Expected memory to contain fact \"{expected}\", but facts were: [{facts}].");
                }
            });

        runner.RegisterThen(
            @"script is valid",
            (_, _, _) =>
            {
                if (!capabilities.IsValid)
                {
                    throw new BddAssertionException(string.Join("; ", capabilities.ValidationErrors));
                }
                return Task.CompletedTask;
            });

        runner.RegisterThen(
            @"script subscribes to ""(.*)""",
            (_, args, _) =>
            {
                var expectedSignal = args[0];
                if (!capabilities.SubscribedSignals.Contains(expectedSignal, StringComparer.OrdinalIgnoreCase))
                {
                    throw new BddAssertionException(
                        $"Expected script '{scriptId}' to subscribe to \"{expectedSignal}\", but subscribed signals were [{string.Join(", ", capabilities.SubscribedSignals)}].");
                }
                return Task.CompletedTask;
            });

        CreatorTwinScenarioBindings.RegisterDomainTwinSteps(runner, scriptId, csharpSource, logger);
        return runner;
    }

    internal static async Task EnsureBehaviorsMountedAsync(
        TestOsBddContext ctx,
        string scriptId,
        string csharpSource,
        bool includeCompanionDefaults,
        CancellationToken ct)
    {
        ctx.EnsureInitialized("creator-behavior-os", os =>
        {
            os.Register(typeof(AIModule).Assembly);
            os.Register(typeof(AppsModule).Assembly);
            var scope = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));
            ctx.TrackDisposable(scope);
        });

        using (EnterOwner(ctx))
        {
            var host = ctx.Brain.Get<IBehaviorHost>(IBehaviorHost.DefaultKey);

            if (!ctx.Items.ContainsKey("under-test-mounted"))
            {
                ctx.Items["under-test-mounted"] = true;
                await MountStrictAsync(host, scriptId, csharpSource, ct).ConfigureAwait(false);
            }

            if (includeCompanionDefaults && !ctx.Items.ContainsKey("companion-defaults-mounted"))
            {
                ctx.Items["companion-defaults-mounted"] = true;
                (string Id, string File)[] companions =
                [
                    (CreatorBehaviorCatalog.DefaultRouterId, InoBehaviorScripts.RouterScript),
                ];

                foreach (var (companionId, file) in companions)
                {
                    if (string.Equals(companionId, scriptId, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    await MountStrictAsync(host, companionId, InoBehaviorScripts.ReadSource(file), ct).ConfigureAwait(false);
                }
            }
        }
    }

    private static async Task MountStrictAsync(IBehaviorHost host, string scriptId, string source, CancellationToken ct)
    {
        var sha = CreatorBehaviorCatalog.ComputeSha256(source);
        var result = await host.Mount(scriptId, source, sha, ct: ct).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            throw new BddAssertionException(
                $"Failed to mount behavior '{scriptId}': {string.Join("; ", result.Errors)}");
        }
    }

    internal static async Task<bool> WaitUntilOrSettledAsync(
        TestOsBddContext ctx,
        Func<Task<bool>> predicate,
        CancellationToken ct)
    {
        var totalWatch = Stopwatch.StartNew();
        var quietWatch = Stopwatch.StartNew();
        var lastSignalCount = -1;
        var lastProcessedTotal = -1L;

        while (totalWatch.Elapsed < TimeSpan.FromSeconds(4))
        {
            await ctx.IdleAsync().ConfigureAwait(false);
            if (await predicate().ConfigureAwait(false))
            {
                return true;
            }

            BehaviorScriptManifest[] mounted;
            using (EnterOwner(ctx))
            {
                var host = ctx.Brain.Get<IBehaviorHost>(IBehaviorHost.DefaultKey);
                mounted = await host.ListMounted(ct).ConfigureAwait(false);
            }

            var faulted = mounted.FirstOrDefault(static m => m.Status == BehaviorMountStatus.Faulted);
            if (faulted is not null)
            {
                throw new BddAssertionException(
                    $"Mounted behavior '{faulted.ScriptId}' faulted: {faulted.LastError ?? "unknown error"}");
            }

            var signalCount = (await ctx.ReadJournaledSignalsAsync(ct: ct).ConfigureAwait(false)).Count;
            var processedTotal = mounted.Sum(static m => m.ProcessedCount);
            if (signalCount != lastSignalCount || processedTotal != lastProcessedTotal)
            {
                lastSignalCount = signalCount;
                lastProcessedTotal = processedTotal;
                quietWatch.Restart();
            }
            else if (quietWatch.Elapsed >= TimeSpan.FromMilliseconds(1500))
            {
                return false;
            }

            await Task.Delay(15, ct).ConfigureAwait(false);
        }

        await ctx.IdleAsync().ConfigureAwait(false);
        return await predicate().ConfigureAwait(false);
    }

    internal static IDisposable EnterOwner(TestOsBddContext ctx)
        => ctx.Os.Edge.Enter(ctx.Os.Edge.Person("owner", "owner", OwnerBrain));

    private static ConversationId ParseConversationId(string raw)
    {
        var trimmed = raw.Trim();
        const string prefix = "conversations/";
        if (trimmed.StartsWith(prefix, StringComparison.Ordinal))
        {
            trimmed = trimmed[prefix.Length..];
        }
        return ConversationId.Parse(trimmed);
    }

    private static string NormalizeConversationKey(string conversationKey)
    {
        var trimmed = conversationKey.Trim();
        return trimmed.StartsWith("conversations/", StringComparison.Ordinal)
            ? trimmed
            : IConversation.KeyOf(ConversationId.Parse(trimmed));
    }

    private static ServiceProvider BuildScenarioServices()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection([new KeyValuePair<string, string?>(IntoChat.OS.Host.Configuration.IntoChatOSNames.HomeKey, ":memory:")])
            .Build();
        var services = new ServiceCollection();
        AIModule.ConfigureServices(services, config);
        AppsModule.ConfigureServices(services, config);
        CreatorTwinScenarioBindings.ConfigureTwinServices(services, config);
        services.RemoveAll<IModelInference>();
        services.RemoveAll<Microsoft.Extensions.AI.IChatClient>();
        services.AddSingleton<IModelInference>(DeterministicScenarioModelInference.Instance);
        services.RemoveAll<ISecretRedactor>();
        services.AddSingleton<ISecretRedactor>(NoopSecretRedactor.Instance);
        services.AddSingleton<DigitalBrain.Scripting.ISimulatedScriptRunner>(new DigitalBrain.Runtime.Synapses.SimulationScriptRunner());
        services.AddSingleton(new IntoChat.OS.Host.Conversations.ConversationDefaults("ino"));
        services.TryAddSingleton(TimeProvider.System);
        return services.BuildServiceProvider();
    }

    private sealed class NoopSecretRedactor : ISecretRedactor
    {
        public static NoopSecretRedactor Instance { get; } = new();

        public ValueTask<string?> Redact(string? text, CancellationToken cancellationToken)
            => ValueTask.FromResult(text);

        public ValueTask<int> TailLength(CancellationToken cancellationToken)
            => ValueTask.FromResult(0);
    }

    private sealed class EmptyConfiguration : IConfiguration
    {
        public static EmptyConfiguration Instance { get; } = new();

        public string? this[string key] { get => null; set { } }
        public IEnumerable<IConfigurationSection> GetChildren() => [];
        public IChangeToken GetReloadToken() => NullChangeToken.Instance;
        public IConfigurationSection GetSection(string key) => new EmptySection(key);

        private sealed class EmptySection(string key) : IConfigurationSection
        {
            public string? this[string childKey] { get => null; set { } }
            public string Key { get; } = key;
            public string Path { get; } = key;
            public string? Value { get => null; set { } }
            public IEnumerable<IConfigurationSection> GetChildren() => [];
            public IChangeToken GetReloadToken() => NullChangeToken.Instance;
            public IConfigurationSection GetSection(string childKey) => new EmptySection($"{Path}:{childKey}");
        }

        private sealed class NullChangeToken : IChangeToken
        {
            public static NullChangeToken Instance { get; } = new();
            public bool HasChanged => false;
            public bool ActiveChangeCallbacks => false;
            public IDisposable RegisterChangeCallback(Action<object?> callback, object? state) => NoOpDisposable.Instance;

            private sealed class NoOpDisposable : IDisposable
            {
                public static NoOpDisposable Instance { get; } = new();
                public void Dispose() { }
            }
        }
    }

    private sealed class DeterministicScenarioModelInference : IModelInference
    {
        public static DeterministicScenarioModelInference Instance { get; } = new();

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
            var schema = request.Options?.ResponseSchemaJson;
            string text;
            if (prompt.Contains("Questions:", StringComparison.Ordinal) && prompt.Contains("- route:", StringComparison.Ordinal))
            {
                var routeChoice = ScenarioModelPatterns.StandingRuleRegex().IsMatch(prompt) ? "StandingOwnerRule" : "DirectInoTurn";
                text = $"{{\"route\":{{\"choice\":\"{routeChoice}\",\"confidence\":0.95}}}}";
            }
            else
            {
                text = schema is not null
                    ? ClassifyScenarioJson(prompt, schema)
                    : $"Echo: {prompt}";
            }

            return Task.FromResult(new InferenceResult(
                [new AiMessage("assistant", [new AiText(text)])],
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

        private static string ClassifyScenarioJson(string prompt, string schema)
        {
            if (schema.Contains("fact", StringComparison.OrdinalIgnoreCase))
            {
                var idx = prompt.IndexOf("Fact:", StringComparison.OrdinalIgnoreCase);
                if (idx >= 0)
                {
                    var rawFact = prompt[(idx + "Fact:".Length)..].Trim().Split('\n')[0].Trim().Trim('"');
                    var encodedFact = JsonEncodedText.Encode(rawFact).ToString();
                    return $"{{\"subject\":\"conversation\",\"fact\":\"{encodedFact}\"}}";
                }

                return """{"subject":"","fact":""}""";
            }

            var expMatch = ScenarioModelPatterns.ExperienceCommandRegex().Match(prompt);
            if (expMatch.Success)
            {
                var expId = JsonEncodedText.Encode(expMatch.Groups["id"].Value).ToString();
                return $"{{\"intent\":\"experience\",\"experienceId\":\"{expId}\"}}";
            }

            var ruleMatch = ScenarioModelPatterns.StandingRuleRegex().Match(prompt);
            if (ruleMatch.Success)
            {
                var ruleText = JsonEncodedText.Encode(ruleMatch.Groups["rule"].Value.Trim().Trim('"', '\'')).ToString();
                return $"{{\"intent\":\"rule\",\"ruleText\":\"{ruleText}\"}}";
            }

            return """{"intent":"reply"}""";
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

internal static partial class ScenarioModelPatterns
{
    [GeneratedRegex(@"(?:^|[\s""'])/experience\s+(?<id>\S+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    public static partial Regex ExperienceCommandRegex();

    [GeneratedRegex(@"(?:Remember rule:|Preference:)\s*(?<rule>[^\r\n""]+)|(?<rule>(?:Always|Never)\s+[^\r\n""]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    public static partial Regex StandingRuleRegex();
}
