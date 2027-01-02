using ArtCraft.Software.Suite.Contracts;
using ArtCraft.Software.Suite.Internal;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Cas;
using IntoChat.Sdk.Tools;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace ArtCraft.Software.Suite.Specs;

public sealed class StudioToolHonestyFacts
{
    [Theory]
    [InlineData("figcraft", "no_such_tool")]
    [InlineData("figcraft", "design.exportTokens")]
    [InlineData("gridcraft", "no_such_tool")]
    public async Task ToolNothingCanRun_FailsAndLeavesTheDocumentAlone(string studioId, string tool)
    {
        var cas = new InMemoryFastCdcInformationStore();
        await using var harness = await SoftwareTestHarness<ArtCraftSuiteSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "alice",
            configureFakes: services =>
            {
                services.Replace(ServiceDescriptor.Singleton<IFastCdcInformationStore>(cas));
                services.Replace(ServiceDescriptor.Singleton<IStorageMounts>(new ArtCraftSteps.EmptyStorageMounts()));
                services.Replace(ServiceDescriptor.Singleton<ISoftwareMcpToolProvider>(new ArtCraftSteps.NoOpMcpToolProvider()));
            },
            ct: TestContext.Current.CancellationToken);
        var studio = harness.Get<IArtCraftStudio>($"alice/{studioId}");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => studio.InvokeToolAsync(
            tool,
            new StorageRef(new StorageUri("storage://local/intochat.figcraft")),
            ct: TestContext.Current.CancellationToken));

        Assert.Contains(tool, error.Message, StringComparison.Ordinal);
        var snapshot = await studio.ReadStateAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, snapshot.Revision);
        Assert.Null(snapshot.ActiveDocument);
    }

    [Fact]
    public void HostPage_AsksTheStudioForItsControlApi()
    {
        var asm = typeof(ArtCraftWebEndpoints).Assembly;
        using var stream = asm.GetManifestResourceStream(
            asm.GetManifestResourceNames().Single(static n => n.EndsWith("host.html", StringComparison.OrdinalIgnoreCase)))!;
        using var reader = new StreamReader(stream);
        var frameUrl = reader.ReadToEnd().Split('\n').Single(static l => l.Contains("const targetSrc", StringComparison.Ordinal));

        Assert.Contains("&control=1", frameUrl, StringComparison.Ordinal);
    }
}
