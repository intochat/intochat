using System.Text;
using System.Text.Json;
using IntoChat.OS.Modules.ArtCraft;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Apps.Tests.Unit;

// The ArtCraft studio page reads and saves its documents as workspace files through the hosted storage content route;
// the old /artifacts routes are gone.
public sealed class ArtCraftPageFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void ThePageLoadsAndSavesThroughTheWorkspaceAndTheContentRoute()
    {
        foreach (var descriptor in ArtCraftCatalog.All)
        {
            var page = ArtCraftWebEndpoints.RenderInteractiveStudioHtml(descriptor, "/work/poster.png", "alice");

            Assert.DoesNotContain("/artifacts/", page, StringComparison.Ordinal);
            Assert.Contains("EventSource", page, StringComparison.Ordinal);
            Assert.Contains("studio-document-updated", page, StringComparison.Ordinal);
            Assert.Contains("const brain = \"alice\";", page, StringComparison.Ordinal);
            Assert.Contains("'/workspace/item?path='", page, StringComparison.Ordinal);
            // A save takes a ticket and uploads to the url it gives; a file that is there is replaced only on the person's answer.
            Assert.Contains("granted.url", page, StringComparison.Ordinal);
            Assert.Contains("found.overwrites", page, StringComparison.Ordinal);
            Assert.Contains("window.confirm(", page, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void WithoutAPersonsSessionThePageHasNoBrainAndTouchesNoFiles()
    {
        var script = ArtCraftWebEndpoints.RenderVfsBridgeScript(ArtCraftCatalog.Get("photocraft"));

        Assert.Contains("const brain = null;", script, StringComparison.Ordinal);
        Assert.Contains("if (!brain ", script, StringComparison.Ordinal);
    }

    [Fact]
    public void FigCraftCatalogSupportsVectorAndRasterImportExtensions()
    {
        var figcraft = ArtCraftCatalog.Get("figcraft");

        foreach (var ext in new[] { ".fig", ".figcraft", ".svg", ".png", ".jpg", ".jpeg", ".webp" })
        {
            Assert.Contains(ext, figcraft.SupportedExtensions, StringComparer.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void VfsBridgeScriptInjectsSyntheticDropAndRecentsPickerForFigCraft()
    {
        var script = ArtCraftWebEndpoints.RenderVfsBridgeScript(
            ArtCraftCatalog.Get("figcraft"),
            "/work/ui-kit.fig",
            "alice");

        Assert.Contains("figcraft_canvas", script, StringComparison.Ordinal);
        Assert.Contains("new DragEvent('drop'", script, StringComparison.Ordinal);
        Assert.Contains("loadArtifactBytes", script, StringComparison.Ordinal);
        Assert.Contains("listRecents", script, StringComparison.Ordinal);
        Assert.Contains("recordRecent", script, StringComparison.Ordinal);
        Assert.Contains("openWorkspacePicker", script, StringComparison.Ordinal);
        Assert.Contains("'/recents'", script, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StudioRecentsEndpointsRecordAndListPerBrainRecents()
    {
        var store = new ArtCraftWebEndpoints.StudioRecentsStore();
        var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton(store)
            .BuildServiceProvider();

        var postContext = new DefaultHttpContext { RequestServices = services };
        postContext.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes("{\"path\":\"/work/designs/landing.fig\"}"));
        postContext.Response.Body = new MemoryStream();
        var postResult = await ArtCraftWebEndpoints.RecordStudioRecentAsync("alice", "figcraft", postContext, Ct);
        await postResult.ExecuteAsync(postContext);
        Assert.Equal(StatusCodes.Status200OK, postContext.Response.StatusCode);

        var getContext = new DefaultHttpContext { RequestServices = services };
        getContext.Response.Body = new MemoryStream();
        var getResult = await ArtCraftWebEndpoints.GetStudioRecentsAsync("alice", "figcraft", getContext, Ct);
        await getResult.ExecuteAsync(getContext);
        Assert.Equal(StatusCodes.Status200OK, getContext.Response.StatusCode);

        getContext.Response.Body.Position = 0;
        using var json = await JsonDocument.ParseAsync(getContext.Response.Body, cancellationToken: Ct);
        var recents = json.RootElement.GetProperty("recents");
        Assert.Equal(1, recents.GetArrayLength());
        Assert.Equal("/work/designs/landing.fig", recents[0].GetProperty("path").GetString());
        Assert.Equal("landing.fig", recents[0].GetProperty("name").GetString());
        Assert.Equal("recent", recents[0].GetProperty("source").GetString());

        // Unknown studio returns 404.
        var unknownContext = new DefaultHttpContext { RequestServices = services };
        unknownContext.Response.Body = new MemoryStream();
        var unknownResult = await ArtCraftWebEndpoints.GetStudioRecentsAsync("alice", "unknown-studio", unknownContext, Ct);
        await unknownResult.ExecuteAsync(unknownContext);
        Assert.Equal(StatusCodes.Status404NotFound, unknownContext.Response.StatusCode);
    }
}
