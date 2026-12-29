using System.IO.Compression;
using System.Text;
using ArtCraft.Software.Suite.Contracts;
using ArtCraft.Software.Suite.Internal;
using ArtCraft.Software.Suite.Internal.Codecs;
using Xunit;

namespace ArtCraft.Software.Suite.Specs;

public sealed class StudioBridgeAndLeaseFacts
{
    [Fact]
    public void StudioBridgeHubReportsNoActiveSessionBeforeWebSocketConnects()
    {
        var hub = new StudioBridgeHub();
        Assert.False(hub.HasActiveSession(new BrainId("owner"), "gridcraft"));
    }

    [Fact]
    public async Task StudioBridgeHubWaitForReadyTimesOutCleanlyWhenNoWindowIsOpen()
    {
        var hub = new StudioBridgeHub();
        var brain = new BrainId("owner");
        var ready = await hub.WaitForReadyAsync(
            brain,
            "gridcraft",
            TimeSpan.FromMilliseconds(30),
            TestContext.Current.CancellationToken);
        Assert.False(ready);
        Assert.Equal(0, hub.PendingReadyWaiterCount(brain, "gridcraft"));
    }

    [Fact]
    public void ArtCraftLiveToolContributorExposesInspectCommandsExecuteSaveAndScreenshot()
    {
        var contributor = new ArtCraftLiveToolContributor(new StudioBridgeHub());
        var names = contributor.DescribeTools().Select(static t => t.Name).ToArray();

        Assert.Contains(ArtCraftLiveToolContributor.InspectTool, names);
        Assert.Contains(ArtCraftLiveToolContributor.CommandsTool, names);
        Assert.Contains(ArtCraftLiveToolContributor.ExecuteTool, names);
        Assert.Contains(ArtCraftLiveToolContributor.SaveTool, names);
        Assert.Contains(ArtCraftLiveToolContributor.ScreenshotTool, names);
    }

    [Fact]
    public void ArtCraftCatalogNormalizesVideoCraftAliasAndRelativePaths()
    {
        var desc = ArtCraftCatalog.Find("videocraft");
        Assert.NotNull(desc);
        Assert.Equal("filmcraft", desc.Id);
        Assert.Equal("reports/q4.xlsx", ArtCraftCatalog.NormalizeRelativePath("/work/reports/q4.xlsx"));
    }

    [Fact]
    public void ArtCraftCatalogOrdersVersionedDirectoriesBySemVer()
    {
        Assert.True(ArtCraftCatalog.CompareVersionedDirectoryNames("photocraft-0.10.0", "photocraft-0.9.0") > 0);
        Assert.True(ArtCraftCatalog.CompareVersionedDirectoryNames("0.24.6", "0.21.0") > 0);
    }

    [Fact]
    public void GridCraftWorkbookEmitsAndPreservesStylesPartAndSupportsMultiLetterColumns()
    {
        var wb = new GridCraftWorkbook();
        wb.SetCell("AA1", "10");
        wb.SetCell("AA2", "25");
        wb.SetCell("AB1", "=SUM(AA1:AA2)");
        Assert.Equal(35d, wb.EvaluateNumeric("AB1"), precision: 6);

        var bytes = wb.ExportXlsxBytes();
        using (var ms = new MemoryStream(bytes))
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Read))
        {
            Assert.NotNull(zip.GetEntry("xl/styles.xml"));
        }

        // Round-trip preserves custom xl/styles.xml verbatim
        var customStyles = "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><customMarker/></styleSheet>";
        byte[] customXlsx;
        using (var ms = new MemoryStream())
        {
            ms.Write(bytes, 0, bytes.Length);
            ms.Position = 0;
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Update, leaveOpen: true))
            {
                zip.GetEntry("xl/styles.xml")?.Delete();
                var entry = zip.CreateEntry("xl/styles.xml");
                using var sw = new StreamWriter(entry.Open(), Encoding.UTF8);
                sw.Write(customStyles);
            }

            customXlsx = ms.ToArray();
        }

        var reloaded = GridCraftWorkbook.LoadXlsx(customXlsx);
        Assert.Equal("10", reloaded.GetRaw("AA1"));
        Assert.Equal(35d, reloaded.EvaluateNumeric("AB1"), precision: 6);

        var reExported = reloaded.ExportXlsxBytes();
        using var outMs = new MemoryStream(reExported);
        using var outZip = new ZipArchive(outMs, ZipArchiveMode.Read);
        using var sr = new StreamReader(outZip.GetEntry("xl/styles.xml")!.Open(), Encoding.UTF8);
        Assert.Contains("customMarker", sr.ReadToEnd(), StringComparison.Ordinal);
    }

    [Fact]
    public void ArtCraftWebEndpointsResolvesAppSnippetsFallbackAndRejectsTraversal()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "artcraft-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var snippetFile = Path.Combine(tempRoot, "snippets", "eframe-test", "inline0.js");
            Directory.CreateDirectory(Path.GetDirectoryName(snippetFile)!);
            File.WriteAllText(snippetFile, "export function ok() {}");

            var resolved = ArtCraftWebEndpoints.ResolveStudioAssetPath(tempRoot, "app/snippets/eframe-test/inline0.js");
            Assert.Equal(Path.GetFullPath(snippetFile), resolved);

            Assert.Null(ArtCraftWebEndpoints.ResolveStudioAssetPath(tempRoot, "../escape.js"));
            Assert.Null(ArtCraftWebEndpoints.ResolveStudioAssetPath(tempRoot, "app/../../escape.js"));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void ArtCraftWebEndpointsRevalidatesUnhashedManifestsAndCachesHashedAssets()
    {
        Assert.True(ArtCraftWebEndpoints.ShouldRevalidateAsset("index.html"));
        Assert.True(ArtCraftWebEndpoints.ShouldRevalidateAsset("app/parts.txt"));
        Assert.True(ArtCraftWebEndpoints.ShouldRevalidateAsset("app/photocraft-web.js"));
        Assert.True(ArtCraftWebEndpoints.ShouldRevalidateAsset("fonts/manifest.txt"));

        Assert.False(ArtCraftWebEndpoints.ShouldRevalidateAsset("photocraft-web-boot-a84ceaca6ab37a7e_bg.wasm"));
        Assert.False(ArtCraftWebEndpoints.ShouldRevalidateAsset("app/photocraft-web-546203b0e836c332.part-aa"));
    }
}
