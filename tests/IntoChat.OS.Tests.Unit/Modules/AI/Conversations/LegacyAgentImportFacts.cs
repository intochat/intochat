using DigitalBrain;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Invocation;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Testing;
using IntoChat.OS.Host.Conversations;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Conversations;

// The old agent neuron is a read-only reader: a conversation imports the history an earlier version stored at
// ino/conversations/* once, and nothing writes the old record.
public sealed class LegacyAgentImportFacts
{
    private static readonly BrainId Host = new("legacyagent");
    private static readonly DateTimeOffset At = new(2026, 11, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task AnOldInoConversationIsImportedOnFirstRead()
    {
        await using var os = Start();
        using (os.Edge.Enter(os.Edge.Person("owner", "owner", Host)))
        {
            var convId = ConversationId.New();
            os.SeedStoredState(LegacyId(convId), Stored(new AgentStorage
            {
                Revision = 1,
                Version = 4,
                Definition = new AgentDefinition { Instructions = "Be brief." },
                Transcript = [Message("user", "one"), Message("assistant", "r1"), Message("user", "two"), Message("assistant", "r2")],
                Runs = [Completed("run-1", "one", "r1", At), Completed("run-2", "two", "r2", At.AddMinutes(1))],
            }));

            var view = await os.Get<IConversation>(new NeuronId(Host, IConversation.Type, IConversation.KeyOf(convId))).Read();

            Assert.Equal(["one", "r1", "two", "r2"], view.Entries.OfType<Said>().Select(static said => said.Text));
            Assert.Equal(2, view.Runs.Length);
        }
    }

    [Fact]
    public async Task ARunTheOldAgentLeftOpenReadsAsInterrupted()
    {
        await using var os = Start();
        using (os.Edge.Enter(os.Edge.Person("owner", "owner", Host)))
        {
            var convId = ConversationId.New();
            os.SeedStoredState(LegacyId(convId), Stored(new AgentStorage
            {
                Revision = 1,
                Runs = [Completed("run-1", "one", "r1", At)],
                ActiveRun = new AgentRun("run-2", AgentRunStatus.Running, "two", At.AddMinutes(1))
                {
                    ToolCalls = [new AgentToolCall("call-1", "files_write", "{}")],
                },
            }));

            var state = await os.Get<ILegacyAgent>(LegacyId(convId)).Read();

            Assert.Null(state.ActiveRun);
            Assert.Equal(["run-1", "run-2"], state.Runs.Select(static run => run.RunId));
            var interrupted = state.Runs[1];
            Assert.Equal(AgentRunStatus.Interrupted, interrupted.Status);
            Assert.Equal("tool_interrupted", Assert.Single(interrupted.ToolCalls).Code);
        }
    }

    [Fact]
    public async Task AnAgentThatStoredNothingImportsNothing()
    {
        await using var os = Start();
        using (os.Edge.Enter(os.Edge.Person("owner", "owner", Host)))
        {
            var view = await os.Get<IConversation>(new NeuronId(Host, IConversation.Type, IConversation.KeyOf(ConversationId.New()))).Read();

            Assert.Empty(view.Entries.OfType<Said>());
        }
    }

    // Nothing writes the old neuron: its contract is the two reads alone.
    [Fact]
    public void TheReaderOnlyReads()
        => Assert.Equal(["Read", "Transcript"], typeof(ILegacyAgent).GetMethods().Select(static method => method.Name).Order(StringComparer.Ordinal));

    private static NeuronId LegacyId(ConversationId id) => new(Host, "agent", "ino/conversations/" + id.Value);

    private static AiMessage Message(string role, string text) => new(role, [new AiText(text)]);

    private static AgentRun Completed(string runId, string userText, string reply, DateTimeOffset startedAt)
        => new(runId, AgentRunStatus.Completed, userText, startedAt, startedAt.AddSeconds(2), reply);

    private static string Stored(AgentStorage state)
        => System.Text.Json.JsonSerializer.Serialize(state, RuntimeProtocol.OptionsFor(typeof(AgentStorage)));

    private static TestOS Start()
    {
        var services = new ServiceCollection()
            .AddSingleton<ISecretRedactor>(new NoSecrets())
            .AddSingleton<IAiCredentials>(new NoProviders())
            .AddSingleton(new NeuronSurface())
            .AddSingleton<ModelCatalog>()
            .AddSingleton(TimeProvider.System)
            .AddSingleton<IConversationMigrationService, ConversationMigrationService>()
            .AddSingleton(new ConversationDefaults(DefaultAgentId: "ino", LegacyAgentKeyPrefix: "ino/conversations/"));
        services.AddOptions<AIOptions>();
        return TestOS.Local(options => options.Services = services.BuildServiceProvider())
            .Register<ConversationNeuron>()
            .Register<LegacyAgentNeuron>();
    }

    private sealed class NoSecrets : ISecretRedactor
    {
        public ValueTask<string?> Redact(string? text, CancellationToken cancellationToken) => ValueTask.FromResult(text);
        public ValueTask<int> TailLength(CancellationToken cancellationToken) => ValueTask.FromResult(0);
    }

    private sealed class NoProviders : IAiCredentials
    {
        public Task<IntegrationSnapshot> StatusOf(string integrationId, CancellationToken cancellationToken = default)
            => Task.FromResult(new IntegrationSnapshot { IntegrationId = integrationId, Status = IntegrationStatus.Unconfigured });
        public Task<long> GenerationOf(string integrationId, CancellationToken cancellationToken = default) => Task.FromResult(0L);
        public Task<ReleasedIntegration> MaterializeAsync(string integrationId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<string> ReleaseSecretAsync(string integrationId, string field, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<string?> BrainKey(string brainId, AiProvider provider, CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }
}
