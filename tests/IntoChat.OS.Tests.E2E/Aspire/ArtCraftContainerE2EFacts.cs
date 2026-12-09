using System.Text.Json;
using DigitalBrain.Modules.Configuration;
using IntoChat.OS.Aspire.Hosting;
using IntoChat.OS.Client;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.Modules.ArtCraft.Aspire.Hosting;

namespace IntoChat.OS.Kernel.Tests.E2E.Aspire;

[Trait("tier", "nightly")]
[Collection(OsAppHostCollection.Name)]
public sealed class ArtCraftContainerE2EFacts
{
    private static readonly byte[] OnePixelPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGP4z8AAAAMBAQDJ/pLvAAAAAElFTkSuQmCC");

    [Fact]
    public async Task UnifiedArtCraftMcpContainerStartsUnderAspireAndEditsBrainWorkspaceDocumentEndToEnd()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = new OsAppHostFixture(
            [
                $"--{ModuleConfiguration.ModuleSection(ArtCraftModuleHosting.ModuleName)}:Enabled=true",
                $"--{ModuleConfiguration.ModuleOptionsSection(ArtCraftModuleHosting.ModuleName)}:ExplicitStartAll=false",
            ],
            TimeSpan.FromSeconds(300));
        await host.InitializeAsync();
        await host.App.ResourceNotifications.WaitForResourceHealthyAsync(ResourceNames.Child(ArtCraftModuleHosting.ModuleName, "mcp"), ct);

        var workspaceDir = Path.Combine(host.Home, "brains", host.Scope, "workspace");
        Directory.CreateDirectory(workspaceDir);
        await File.WriteAllBytesAsync(Path.Combine(workspaceDir, "portrait.png"), OnePixelPng, ct);

        using var edge = new NeuronsEdge(host.Os.BaseAddress!, host.Scope, new CliProof(CliProofKind.Presence, host.PresenceToken), app: null);
        var studioKey = $"{host.Scope}/{IArtCraftStudio.StudioKey}";

        var sessionBytes = await edge.Call("artcraft.studio", studioKey, nameof(IArtCraftStudio.Open), JsonSerializer.SerializeToUtf8Bytes(new object?[] { "photocraft" }), ct);
        var session = JsonSerializer.Deserialize<ArtCraftSession>(sessionBytes, JsonSerializerOptions.Web)!;
        Assert.Equal("photocraft", session.App);
        Assert.Equal("/artcraft/photocraft/index.html", session.WebUrl);

        var editArgs = JsonSerializer.SerializeToUtf8Bytes(new object?[] { "photocraft", "/work/portrait.png", "image.adjustments.desaturate", "{}", "/work/portrait.mono.png", null });
        var editBytes = await edge.Call("artcraft.studio", studioKey, nameof(IArtCraftStudio.EditDocument), editArgs, ct);
        var editResult = JsonSerializer.Deserialize<StudioEditResult>(editBytes, JsonSerializerOptions.Web)!;
        Assert.Equal("/work/portrait.mono.png", editResult.OutputDocument);
        Assert.True(File.Exists(Path.Combine(workspaceDir, "portrait.mono.png")));

        var vectorBytes = await edge.Call("artcraft.studio", studioKey, nameof(IArtCraftStudio.Open), JsonSerializer.SerializeToUtf8Bytes(new object?[] { "vectorcraft" }), ct);
        Assert.Equal("vectorcraft", JsonSerializer.Deserialize<ArtCraftSession>(vectorBytes, JsonSerializerOptions.Web)!.App);
    }
}
