using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using IntoChat.Capabilities.Secrets;

namespace IntoChat.Modules.AI.Tests;

// Integration tier: the plain AI neurons on TestOS and on SiloHost.Local, the model neurons over a gated fake inference.
public sealed class AiFixture : BothRuntimesFixture
{
    public static TheoryData<NeuronRuntimeKind> Kinds => NeuronRuntimeKinds.Both;

    public GatedInference Inference { get; } = new();

    protected override IReadOnlyList<Type> Modules { get; } = [typeof(AIModule), typeof(IntoChat.Modules.Identity.IdentityModule)];

    protected override void ConfigureTestOS(IServiceCollection services)
    {
        services.AddSingleton<IntoChat.Modules.AI.Models.IModelInference>(Inference);
        services.AddSingleton<IntoChat.Modules.AI.Memory.IMemoryEmbedder>(new IntoChat.Modules.AI.Memory.HybridMemoryEmbedder());
        services.AddSingleton<IntoChat.Modules.AI.Conversations.IConversationMigrationService, IntoChat.Modules.AI.Conversations.ConversationMigrationService>();
        services.AddSingleton<ISecretRedactor, NoSecrets>();
        services.AddSingleton(TimeProvider.System);
    }

    // The AI neurons' [Signal] records live in the contracts assembly, beside the module's.
    protected override void ConfigureSilo(IServiceCollection services)
    {
        services.AddJournalPayloads(typeof(IntoChat.Modules.AI.Agents.IAgentAsk).Assembly);
        // ConversationChanged lives in Shell.Contracts; ConversationNeuron lives in AIModule.
        services.AddJournalPayloads(typeof(IntoChat.Modules.Flutter.Conversations.ConversationChanged).Assembly);
        services.AddSingleton<IntoChat.Modules.AI.Models.IModelInference>(Inference);
        services.AddSingleton<IntoChat.Modules.AI.Memory.IMemoryEmbedder>(new IntoChat.Modules.AI.Memory.HybridMemoryEmbedder());
        services.AddSingleton<IntoChat.Modules.AI.Conversations.IConversationMigrationService, IntoChat.Modules.AI.Conversations.ConversationMigrationService>();
        services.AddSingleton<ISecretRedactor, NoSecrets>();
    }

    private sealed class NoSecrets : ISecretRedactor
    {
        public ValueTask<string?> Redact(string? text, CancellationToken cancellationToken) => ValueTask.FromResult(text);

        public ValueTask<int> TailLength(CancellationToken cancellationToken) => ValueTask.FromResult(0);
    }
}
