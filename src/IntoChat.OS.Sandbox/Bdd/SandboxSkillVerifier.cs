using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DigitalBrain;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using DigitalBrain.Testing.Bdd;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Google.Gmail;
using IntoChat.OS.Modules.Microsoft.GitHub;
using IntoChat.OS.Modules.Microsoft.GitHub.Signals;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Modules.Tools;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Sandbox.Bdd;

/// <summary>
/// Out-of-process / sandboxed Reqnroll Gherkin <c>.feature</c> parser and scenario verifier powered by
/// <see cref="InMemoryFeatureRunner"/>, <see cref="TestOS"/>, <see cref="IBehaviorHost"/>,
/// <see cref="AIModule"/>, and Roslyn/GitHub/Gmail domain twins.
/// </summary>
internal static partial class SandboxSkillVerifier
{
    private static readonly BrainId OwnerBrain = new("owner");

    public static async Task<VerifySkillWireResponse> VerifyAsync(
        VerifySkillWireRequest request,
        IRoslynSandboxBridge? roslynBridge = null,
        ILogger? logger = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ScriptId);

        var scriptId = request.ScriptId.Trim();
        var csharpSource = request.CSharpSource ?? string.Empty;
        var featureText = request.FeatureText ?? string.Empty;
        var summary = CreatorStateSpaceInspector.AnalyzeBehaviorSource(scriptId, csharpSource);
        var sha = CreatorBehaviorCatalog.ComputeSha256(csharpSource);
        var isValid = !string.IsNullOrWhiteSpace(csharpSource);
        var signals = request.SubscribedSignals is { Length: > 0 } supplied
            ? supplied
            : [.. summary.Triggers];

        var capabilities = new BehaviorCapabilities(
            scriptId,
            sha,
            [.. summary.Capabilities],
            signals,
            [],
            isValid,
            isValid ? [] : ["Behavior script source cannot be empty."]);

        var totalWatch = Stopwatch.StartNew();
        var parsed = string.IsNullOrWhiteSpace(featureText)
            ? new GherkinFeature("Untitled Feature", [], [])
            : InMemoryFeatureRunner.Parse(featureText);

        if (parsed.Scenarios.Count == 0)
        {
            totalWatch.Stop();
            const string error = "No Gherkin Scenario blocks were found in the .feature specification.";
            var synthetic = new VerifySkillScenarioWire(
                "Specification validation",
                Passed: false,
                ElapsedMs: Math.Round(totalWatch.Elapsed.TotalMilliseconds, 2),
                FailureMessage: error,
                Steps: [new VerifySkillStepWire("Given", "a valid .feature specification", 1, false, 0, error)],
                CausalTrace: []);
            return new VerifySkillWireResponse(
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

            var failedScenarios = parsed.Scenarios.Select(sc => new VerifySkillScenarioWire(
                sc.Name,
                Passed: false,
                ElapsedMs: 0,
                FailureMessage: compileFailure,
                Steps: [.. sc.Steps.Select(s => new VerifySkillStepWire(s.Keyword, s.Text, s.LineNumber, false, 0, compileFailure))],
                CausalTrace: [])).ToArray();

            return new VerifySkillWireResponse(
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

        var runner = BuildRunner(scriptId, csharpSource, capabilities, logger, roslynBridge);
        var runResult = await runner.RunAsync(parsed, ct).ConfigureAwait(false);
        totalWatch.Stop();

        var scenarioResults = runResult.Scenarios.Select(sc =>
        {
            var steps = sc.Steps.Select(step => new VerifySkillStepWire(
                step.Step.Keyword,
                step.Step.Text,
                step.Step.LineNumber,
                step.Passed,
                Math.Round(step.Elapsed.TotalMilliseconds, 2),
                step.FailureMessage)).ToArray();

            var trace = sc.JournaledSignals is { Count: > 0 } journaled
                ? journaled.Select(static s => $"signal:{s}").ToArray()
                : [];

            return new VerifySkillScenarioWire(
                sc.ScenarioName,
                sc.Passed,
                Math.Round(sc.Elapsed.TotalMilliseconds, 2),
                sc.FailureMessage,
                steps,
                trace);
        }).ToArray();

        var passedCount = scenarioResults.Count(static s => s.Passed);
        var failedCount = scenarioResults.Length - passedCount;
        var reportSummary = string.Join('\n', scenarioResults.Select(r => r.Passed
            ? string.Create(CultureInfo.InvariantCulture, $"✓ {r.ScenarioName} ({r.ElapsedMs:0.0}ms)")
            : string.Create(CultureInfo.InvariantCulture, $"✗ {r.ScenarioName}: {r.FailureMessage}")));

        return new VerifySkillWireResponse(
            ScriptId: scriptId,
            FeatureName: runResult.FeatureName,
            Passed: runResult.Passed,
            TotalCount: scenarioResults.Length,
            PassedCount: passedCount,
            FailedCount: failedCount,
            ElapsedMs: Math.Round(totalWatch.Elapsed.TotalMilliseconds, 2),
            Summary: reportSummary,
            Scenarios: scenarioResults);
    }

    private static InMemoryFeatureRunner BuildRunner(
        string scriptId,
        string csharpSource,
        BehaviorCapabilities capabilities,
        ILogger? logger,
        IRoslynSandboxBridge? roslynBridge)
    {
        var messageSequence = 0;
        var runner = new InMemoryFeatureRunner()
            .ConfigureTestOS(options =>
            {
                options.DefaultBrain = OwnerBrain;
                options.Services = BuildScenarioServices(roslynBridge);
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

        runner.RegisterThen(
            @"script follows UI Kit conventions",
            (_, _, _) =>
            {
                var violations = CreatorBehaviorVerifier.InspectUiKitConventions(csharpSource);
                if (violations.Length > 0)
                {
                    throw new BddAssertionException(string.Join(" ", violations));
                }
                return Task.CompletedTask;
            });

        runner.RegisterThen(
            @"script uses UI Kit control ""(.*)""",
            (_, args, _) =>
            {
                var expectedControl = args[0].Trim();
                var detected = CreatorBehaviorVerifier.DetectUiKitControls(csharpSource);
                if (!detected.Contains(expectedControl, StringComparer.OrdinalIgnoreCase)
                    && !csharpSource.Contains(expectedControl, StringComparison.Ordinal))
                {
                    throw new BddAssertionException(
                        $"Expected script '{scriptId}' to use UI Kit control \"{expectedControl}\", but detected controls were [{string.Join(", ", detected)}].");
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
        var box = ctx.Os.Services.GetRequiredService<ScenarioOsBox>();
        ctx.EnsureInitialized("creator-behavior-os", os =>
        {
            box.Os = os;
            os.Register(typeof(AIModule).Assembly, [typeof(AIModule), typeof(AppsModule), typeof(RoslynModule)]);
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
        CancellationToken ct,
        TimeProvider? timeProvider = null)
    {
        var clock = timeProvider ?? TimeProvider.System;
        var totalWatch = Stopwatch.StartNew();
        var quietWatch = Stopwatch.StartNew();
        var lastSignalCount = -1;
        var lastProcessedTotal = -1L;
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(15), clock);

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

            if (!await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                break;
            }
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

    private sealed class ScenarioOsBox
    {
        public TestOS? Os { get; set; }
    }

    private sealed class ScenarioCallerAmbient(ScenarioOsBox box) : DigitalBrain.Access.ICallerAmbient
    {
        public DigitalBrain.Access.Caller? Current => box.Os?.Edge.Current;
    }

    private sealed class ScenarioObserver(BrainType[] types) : IBrainObserver
    {
        public IAsyncEnumerable<BrainInstance> Instances<T>(CancellationToken cancellationToken) where T : class
            => AsyncEnumerable.Empty<BrainInstance>();
        public IAsyncEnumerable<BrainInstance> Instances(string? type, CancellationToken cancellationToken = default)
            => AsyncEnumerable.Empty<BrainInstance>();
        public Task<BrainType[]> Types(CancellationToken cancellationToken = default) => Task.FromResult(types);
        public Task<string[]> Brains(CancellationToken cancellationToken = default) => Task.FromResult<string[]>([]);
        public Task<ObservedWire[]> Wires(CancellationToken cancellationToken = default) => Task.FromResult<ObservedWire[]>([]);
        public IAsyncEnumerable<SignalDelivery> Deliveries(CancellationToken cancellationToken = default) => AsyncEnumerable.Empty<SignalDelivery>();
        public Task<JsonElement?> State(NeuronId id, CancellationToken cancellationToken = default) => Task.FromResult<JsonElement?>(null);
    }

    private static ServiceProvider BuildScenarioServices(IRoslynSandboxBridge? roslynBridge = null)
    {
        var box = new ScenarioOsBox();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(
            [
                new KeyValuePair<string, string?>(IntoChat.OS.Host.Configuration.IntoChatOSNames.HomeKey, ":memory:"),
                new KeyValuePair<string, string?>(IntoChat.OS.Host.Configuration.IntoChatOSNames.TopologyKey, IntoChat.OS.Host.Configuration.IntoChatOSNames.TopologyCloud),
            ])
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton(box);
        if (roslynBridge is not null)
        {
            services.AddSingleton(roslynBridge);
        }
        AIModule.ConfigureServices(services, config);
        AppsModule.ConfigureServices(services, config);
        CreatorTwinScenarioBindings.ConfigureTwinServices(services, config);
        services.RemoveAll<IntoChat.OS.Modules.Flutter.Conversations.IConversationTurnRouter>();
        services.RemoveAll<IModelInference>();
        services.RemoveAll<IChatClient>();
        services.AddSingleton<IChatClient>(DeterministicScenarioChatClient.Instance);
        services.RemoveAll<DigitalBrain.Access.EdgeAuthority>();
        services.AddSingleton(_ => box.Os!.Edge);
        services.RemoveAll<INeuronProxies>();
        services.AddSingleton(_ => box.Os!.Proxies);
        services.RemoveAll<DigitalBrain.Runtime.Http.Surface.NeuronSurface>();
        services.AddSingleton(_ =>
        {
            var compiled = new IntoChat.OS.Host.Kernel.CompiledTypes([typeof(AIModule).Assembly, typeof(AppsModule).Assembly]);
            var observer = new ScenarioObserver(compiled.Entries);
            return new DigitalBrain.Runtime.Http.Surface.NeuronSurface(
                box.Os!.Proxies,
                observer,
                new IntoChat.OS.Host.Kernel.NeuronTypeSearch(observer, [], null),
                callers: new ScenarioCallerAmbient(box));
        });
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

    private sealed class DeterministicScenarioChatClient : IChatClient
    {
        public static DeterministicScenarioChatClient Instance { get; } = new();

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var list = messages.ToList();
            var prompt = LastUserPrompt(list);
            var schema = options?.ResponseFormat is ChatResponseFormatJson { Schema: { ValueKind: not JsonValueKind.Undefined and not JsonValueKind.Null } el }
                ? el.GetRawText()
                : null;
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

            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, text))
            {
                ModelId = options?.ModelId ?? "echo",
                ResponseId = "resp-1",
                FinishReason = ChatFinishReason.Stop,
                Usage = new UsageDetails { InputTokenCount = 1, OutputTokenCount = 1, TotalTokenCount = 2 },
            });
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var response = await GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
            var full = response.Text;
            var modelId = options?.ModelId ?? "echo";
            if (full.StartsWith("Echo: ", StringComparison.Ordinal) && full.Length > 6)
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, "Echo: ")
                {
                    ModelId = modelId,
                    ResponseId = "resp-1",
                };
                await Task.Yield();
                yield return new ChatResponseUpdate(ChatRole.Assistant, full[6..])
                {
                    ModelId = modelId,
                    ResponseId = "resp-1",
                    FinishReason = ChatFinishReason.Stop,
                };
            }
            else
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, full)
                {
                    ModelId = modelId,
                    ResponseId = "resp-1",
                    FinishReason = ChatFinishReason.Stop,
                };
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null)
            => serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

        public void Dispose() { }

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

        private static string LastUserPrompt(IReadOnlyList<ChatMessage> messages)
        {
            for (var i = messages.Count - 1; i >= 0; i--)
            {
                var msg = messages[i];
                if (msg.Role != ChatRole.User)
                {
                    continue;
                }

                var text = msg.Text;
                if (!string.IsNullOrEmpty(text))
                {
                    return text;
                }
            }

            return string.Empty;
        }
    }

    private static partial class ScenarioModelPatterns
    {
        [GeneratedRegex(@"(?:^|[\s""'])/experience\s+(?<id>\S+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        public static partial Regex ExperienceCommandRegex();

        [GeneratedRegex(@"(?:Remember rule:|Preference:)\s*(?<rule>[^\r\n""]+)|(?<rule>(?:Always|Never)\s+[^\r\n""]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        public static partial Regex StandingRuleRegex();
    }

    private static partial class CreatorTwinScenarioBindings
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
                    await EnsureBehaviorsMountedAsync(ctx, scriptId, csharpSource, includeCompanionDefaults: false, token).ConfigureAwait(false);
                    using (EnterOwner(ctx))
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

                    var matched = await WaitUntilOrSettledAsync(ctx, async () =>
                    {
                        using (EnterOwner(ctx))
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
                    await EnsureBehaviorsMountedAsync(ctx, scriptId, csharpSource, includeCompanionDefaults: false, token).ConfigureAwait(false);
                    using (EnterOwner(ctx))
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
                    var matched = await WaitUntilOrSettledAsync(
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

            using (EnterOwner(ctx))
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

            await EnsureBehaviorsMountedAsync(ctx, scriptId, csharpSource, includeCompanionDefaults: false, ct).ConfigureAwait(false);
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
            await EnsureBehaviorsMountedAsync(ctx, scriptId, csharpSource, includeCompanionDefaults: false, ct).ConfigureAwait(false);
        }

        private static void EnsureTwinNeuronsRegistered(TestOsBddContext ctx)
        {
            _ = GetOrInitTwinScenarioState(ctx);
            ctx.EnsureInitialized("creator-domain-twins", os =>
            {
                os.Register(typeof(RoslynModule).Assembly, [typeof(RoslynModule)]);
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
}
