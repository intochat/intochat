using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Modules.Flutter.Tests;

// Integration tier: the plain Flutter controls on TestOS and on SiloHost.Local.
public sealed class FlutterFixture : BothRuntimesFixture
{
    public static TheoryData<NeuronRuntimeKind> Kinds => NeuronRuntimeKinds.Both;

    protected override IReadOnlyList<Type> Modules { get; } = [typeof(IntoChat.Modules.Apps.WorkspaceModule)];

    // The controls' [Signal] records live in the contracts assembly, beside the module's.
    protected override void ConfigureSilo(IServiceCollection services)
        => services.AddJournalPayloads(typeof(Views.IView).Assembly);
}
