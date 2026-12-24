using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using IntoChat.Capabilities.Secrets;

namespace IntoChat.Modules.AI.Tests;

// Integration tier: the plain AI neurons on TestOS and on SiloHost.Local, the model neurons over a gated fake inference.
public sealed class AiFixture : BothRuntimesFixture
{
    public static TheoryData<NeuronRuntimeKind> Kinds => NeuronRuntimeKinds.Both;

    public GatedInference Inference { get; } = new();

    protected override IReadOnlyList<Type> Modules { get; } = [typeof(InoSoftware), typeof(IntoChat.Modules.Identity.IdentityModule)];

    protected override void ConfigureTestOS(IServiceCollection services)
    {
        services.AddSingleton<IntoChat.Modules.AI.Models.IModelInference>(Inference);
        services.AddSingleton<IntoChat.Modules.AI.Memory.IMemoryEmbedder>(new IntoChat.Modules.AI.Memory.HybridMemoryEmbedder());
        services.AddSingleton<ISecretRedactor, NoSecrets>();
        services.AddSingleton(TimeProvider.System);
    }

    protected override void ConfigureSilo(IServiceCollection services)
    {
        services.AddSingleton<IntoChat.Modules.AI.Models.IModelInference>(Inference);
        services.AddSingleton<IntoChat.Modules.AI.Memory.IMemoryEmbedder>(new IntoChat.Modules.AI.Memory.HybridMemoryEmbedder());
        services.AddSingleton<ISecretRedactor, NoSecrets>();
    }

    private sealed class NoSecrets : ISecretRedactor
    {
        public ValueTask<string?> Redact(string? text, CancellationToken cancellationToken) => ValueTask.FromResult(text);

        public ValueTask<int> TailLength(CancellationToken cancellationToken) => ValueTask.FromResult(0);
    }
}
