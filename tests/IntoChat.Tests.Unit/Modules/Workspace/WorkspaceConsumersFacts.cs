using DigitalBrain;
using IntoChat.Capabilities.Storage;
using IntoChat.Capabilities.Storage.Confinement;
using IntoChat.Modules.LocalDisk;
using IntoChat.Testing;
using IntoChat.Testing.Conformance.Storage;

namespace IntoChat.Modules.Apps.Tests.Unit;

public sealed class WorkspaceConsumersFacts : IDisposable
{
    private static readonly BrainId Brain = new("alice");
    private readonly string _workspace = PathConfinement.Normalize(Directory.CreateTempSubdirectory("consumers-workspace-").FullName);

    [Fact]
    public async Task TheArtCraftEngineRefusesACallWithNoCaller()
    {
        await using var os = TestHost.Local();
        os.With<IStorage>(BrainWorkspaceFiles.ConnectionKey(Brain), new ConfinedDiskStorage([new LocalRoot(LocalCloudNeuron.RootId, _workspace)], new InMemoryOperations(), coordinator: new ConfinedDiskCoordinator(),
            shape: ConfinedDiskShape.Workspace(null, WorkspaceNames.IsHiddenOrSecretSegment)));
        os.Register<ArtCraftEngineNeuron>();
        var engine = os.Get<IArtCraftEngine>(new NeuronId(Brain, "apps.artcraft-engine", "apps/artcraft-engine"));

        await Assert.ThrowsAnyAsync<UnauthorizedAccessException>(() => engine.Execute("artcraft", "open", null, null, "local"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_workspace))
        {
            Directory.Delete(_workspace, recursive: true);
        }
    }
}
