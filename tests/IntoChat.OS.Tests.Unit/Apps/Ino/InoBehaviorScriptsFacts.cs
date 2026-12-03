using System.Runtime.CompilerServices;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Apps.Ino;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Apps.Tests.Unit.Ino;

public sealed class InoBehaviorScriptsFacts
{
    private static readonly BrainId OwnerBrain = new("owner");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void AllDefaultInoScriptsAndNewBehaviorTemplateCompileCleanlyWithin80Lines()
    {
        var scripts = InoBehaviorScripts.DefaultScripts
            .Append(("custom/template", CreatorBehaviorCatalog.NewBehaviorTemplateScript))
            .ToArray();

        foreach (var (scriptId, fileName) in scripts)
        {
            var source = InoBehaviorScripts.ReadSource(fileName);
            var lines = source.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
            Assert.True(lines.Length <= 80, $"Script '{fileName}' has {lines.Length} lines (max 80).");
            Assert.DoesNotContain(": IBehaviorScript", source, StringComparison.Ordinal);
            Assert.DoesNotContain("[Neuron", source, StringComparison.Ordinal);
            Assert.DoesNotContain("System.IO", source, StringComparison.Ordinal);
            Assert.DoesNotContain("HttpClient", source, StringComparison.Ordinal);
            Assert.DoesNotContain("GetEnvironmentVariable", source, StringComparison.Ordinal);
            Assert.DoesNotContain("_" + "_", source, StringComparison.Ordinal);

            var compilation = AppPackageCompiler.Shared.CompileBehaviorScript(scriptId, source);
            Assert.True(compilation.Succeeded, $"'{fileName}' failed compilation: {string.Join("; ", compilation.Errors)}");
            Assert.True(compilation.Capabilities.IsValid, $"'{fileName}' invalid capabilities: {string.Join("; ", compilation.Capabilities.ValidationErrors)}");
            Assert.Empty(compilation.Errors);
        }
    }

    [Fact]
    public async Task InoRouter_UsesLlmIntentClassification_RoutesQuestionsWithoutBogusRules_AndPersistsRulesWhenClassified()
    {
        var services = new ServiceCollection()
            .AddSingleton<ISecretRedactor>(NoSecretsRedactor.Instance)
            .AddSingleton<IMemoryEmbedder>(new HybridMemoryEmbedder())
            .AddSingleton<DigitalBrain.Scripting.ISimulatedScriptRunner>(new DigitalBrain.Runtime.Synapses.SimulationScriptRunner())
            .AddSingleton(TimeProvider.System)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        });
        os.Register<ConversationNeuron>();
        os.Register<MemoryNeuron>();
        os.Register<MemoryConsolidationNeuron>();
        os.Register<IntoChat.OS.Modules.AI.Venn.VennSystemOneNeuron>();
        os.Register<ScriptedSystemOneNeuron>();
        os.Register<AgentTurnEngineNeuron>();
        os.Register<BehaviorHostNeuron>();
        os.Register<ScriptedRouterLlmNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        var host = os.Brain.Get<IBehaviorHost>();
        await InoBehaviorScripts.EnsureDefaultBehaviorsMountedAsync(host, Ct);
        // Second call is idempotent and keeps the 2 default scripts mounted (ino-router + ino-infra).
        await InoBehaviorScripts.EnsureDefaultBehaviorsMountedAsync(host, Ct);

        var mounted = await host.ListMounted(Ct);
        Assert.Equal(2, mounted.Length);
        Assert.Contains(mounted, static m => m.ScriptId == InoBehaviorScripts.RouterScriptId);
        Assert.Contains(mounted, static m => m.ScriptId == InoBehaviorScripts.InfraScriptId);

        await using var replyPostedStream = os.Brain.On<AssistantReplyPosted>(ct: Ct).GetAsyncEnumerator(Ct);

        var conv = os.Brain.Get<IConversation>("conversations/main");

        // 1. Question starting with "Always " must stream a real assistant reply via AgentTurnEngineNeuron.
        await conv.PostUserMessage("Always sunny in Philadelphia?", clientMessageId: "q-always", ct: Ct);

        Assert.True(await replyPostedStream.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5), Ct));
        Assert.Equal("Echo: Always sunny in Philadelphia?", replyPostedStream.Current.Signal.Text);

        var memory = os.Brain.Get<IMemory>();
        Assert.Empty(await memory.ListRules(ct: Ct));

        // 2. Standing preference without any string prefix classified as {"intent":"rule"} saves to IMemory and posts confirmation.
        await conv.PostUserMessage("Keep all answers under 3 bullets", clientMessageId: "r-bullets", ct: Ct);

        Assert.True(await replyPostedStream.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5), Ct));
        Assert.Contains("Remembered standing rule: Keep all answers under 3 bullets", replyPostedStream.Current.Signal.Text, StringComparison.Ordinal);

        var rules = await memory.ListRules(ct: Ct);
        Assert.Contains(rules, static r => r.Body == "Keep all answers under 3 bullets");
    }

    [Fact]
    public async Task InoApp_OnActivate_MountsDefaultBehaviorsForOwner_AndSkipsOrCatchesUnauthorizedCallers()
    {
        var simServices = new ServiceCollection()
            .AddSingleton<DigitalBrain.Scripting.ISimulatedScriptRunner>(new DigitalBrain.Runtime.Synapses.SimulationScriptRunner())
            .BuildServiceProvider();
        var localBrain = new BrainId("local");
        await using var ownerOs = TestOS.Local(o =>
        {
            o.DefaultBrain = localBrain;
            o.Services = simServices;
        });
        ownerOs.RegisterCatalog();
        ownerOs.Register<InoApp>();

        using (ownerOs.Edge.Enter(TestCallers.Stand(ownerOs.Edge.Person("local", "local", localBrain), Standing.Owner)))
        {
            _ = await ownerOs.Get<IScreen>(new NeuronId(localBrain, "app.ino", "default")).Read();
            var mounted = await ownerOs.Brain.Get<IBehaviorHost>().ListMounted(Ct);
            Assert.Equal(2, mounted.Length);
        }

        await using var guestOs = TestOS.Local(o => o.DefaultBrain = OwnerBrain);
        guestOs.RegisterCatalog();
        guestOs.Register<InoApp>();

        using (guestOs.Edge.Enter(guestOs.Edge.Guest("guest", "guest", OwnerBrain)))
        {
            var screen = guestOs.Get<IScreen>(new NeuronId(OwnerBrain, "app.ino", "default"));
            _ = await screen.Read();
            var mounted = await guestOs.Brain.Get<IBehaviorHost>().ListMounted(Ct);
            Assert.Empty(mounted);
        }

        await using var moduleOs = TestOS.Local(o => o.DefaultBrain = OwnerBrain);
        moduleOs.RegisterCatalog();
        moduleOs.Register<InoApp>();

        using (moduleOs.Edge.Enter(moduleOs.Edge.Module("preview-module", OwnerBrain)))
        {
            var screen = moduleOs.Get<IScreen>(new NeuronId(OwnerBrain, "app.ino", "default"));
            _ = await screen.Read();
            var mounted = await moduleOs.Brain.Get<IBehaviorHost>().ListMounted(Ct);
            Assert.Empty(mounted);
        }
    }

    [Neuron("ai.llm"), StatelessNeuron]
    private sealed class ScriptedRouterLlmNeuron : Neuron, ILLM
    {
        public Task<ModelDescriptor> Describe(ModelSelection? selection = null)
            => throw new NotSupportedException();

        public Task<InferenceResult> Generate(InferenceRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public IAsyncEnumerable<InferenceUpdate> GenerateStreaming(InferenceRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<string> Ask(string prompt, string? systemPrompt = null, ModelSelection? model = null, CancellationToken cancellationToken = default)
            => Task.FromResult($"Echo: {prompt}");

        public async IAsyncEnumerable<string> StreamAsync(
            string prompt,
            string? systemPrompt = null,
            ModelSelection? model = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return "Echo: ";
            await Task.Yield();
            yield return prompt;
        }

        public IAsyncEnumerable<string> StreamTurn(
            string prompt,
            string? systemPrompt = null,
            string[]? toolContracts = null,
            string? conversationKey = null,
            ModelSelection? model = null,
            bool includeOpenAppOperations = false,
            CancellationToken cancellationToken = default)
            => StreamAsync(prompt, systemPrompt, model, cancellationToken);

        public Task<string> ClassifyJson(string prompt, string jsonSchema, string? systemPrompt = null, ModelSelection? model = null, CancellationToken cancellationToken = default)
        {
            if (string.Equals(prompt, "Always sunny in Philadelphia?", StringComparison.Ordinal))
            {
                return Task.FromResult("""{"intent":"reply"}""");
            }

            if (string.Equals(prompt, "Keep all answers under 3 bullets", StringComparison.Ordinal))
            {
                return Task.FromResult("""{"intent":"rule","ruleText":"Keep all answers under 3 bullets"}""");
            }

            return Task.FromResult("""{"subject":"","fact":""}""");
        }
    }

    [Neuron("ai.systemone")]
    private sealed class ScriptedSystemOneNeuron : Neuron, IntoChat.OS.Modules.AI.SystemOne.ISystemOne
    {
        public Task<IntoChat.OS.Modules.AI.SystemOne.SystemOneResult> Ask(
            IntoChat.OS.Modules.AI.SystemOne.SystemOneRequest request,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IntoChat.OS.Modules.AI.SystemOne.ConversationRouteDecision> RouteConversationAsync(
            IntoChat.OS.Modules.AI.SystemOne.ConversationRouteRequest request,
            CancellationToken ct = default)
        {
            var isRule = request.UserMessage.Contains("under 3 bullets", StringComparison.OrdinalIgnoreCase);
            return Task.FromResult(isRule
                ? new IntoChat.OS.Modules.AI.SystemOne.ConversationRouteDecision("StandingOwnerRule")
                : new IntoChat.OS.Modules.AI.SystemOne.ConversationRouteDecision("DirectInoTurn", TargetAgent: "ino"));
        }
    }

    private sealed class NoSecretsRedactor : ISecretRedactor
    {
        public static readonly NoSecretsRedactor Instance = new();

        public ValueTask<string?> Redact(string? text, CancellationToken cancellationToken) => ValueTask.FromResult(text);

        public ValueTask<int> TailLength(CancellationToken cancellationToken) => ValueTask.FromResult(0);
    }
}
