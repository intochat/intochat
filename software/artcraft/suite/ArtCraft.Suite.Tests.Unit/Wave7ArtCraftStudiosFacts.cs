using ArtCraft.Suite;

namespace ArtCraft.Suite.Tests.Unit;

public sealed class Wave7ArtCraftStudiosFacts
{
    [Fact]
    public async Task AllStudioFamilies_ExecuteDomainToolsAndPersistRevisions()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Path.Combine(Path.GetTempPath(), $"wave7-artcraft-{Guid.NewGuid():N}");
        try
        {
            var engine = new ArtCraftHeadlessWorkspaceEngine(root, TimeProvider.System);

            var grid1 = await engine.ExecuteToolAsync("b_test", "gridcraft", "sheet.setCell", """{"cell":"A1","value":"15"}""", ct);
            var grid2 = await engine.ExecuteToolAsync("b_test", "gridcraft", "sheet.setCell", """{"cell":"A2","value":"27"}""", ct);
            var grid3 = await engine.ExecuteToolAsync("b_test", "gridcraft", "sheet.setCell", """{"cell":"A3","value":"=SUM(A1:A2)"}""", ct);
            Assert.True(grid1.Ok && grid2.Ok && grid3.Ok);
            Assert.Contains("42", grid3.Summary, StringComparison.Ordinal);

            var photo = await engine.ExecuteToolAsync("b_test", "photocraft", "layer.removeBackground", "{}", ct);
            Assert.True(photo.Ok);
            Assert.Equal("Subject Alpha Mask", photo.Data?["mask"]);

            var film = await engine.ExecuteToolAsync("b_test", "filmcraft", "timeline.addClip", """{"track":"V1","clip":"Intro.mp4"}""", ct);
            Assert.True(film.Ok);
            Assert.Equal("V1", film.Data?["track"]);
            Assert.Equal("Intro.mp4", film.Data?["clip"]);

            var sound = await engine.ExecuteToolAsync("b_test", "soundcraft", "master.normalize", """{"track":"Dialogue","lufs":"-14.0"}""", ct);
            Assert.True(sound.Ok);
            Assert.Equal("-14.0", sound.Data?["lufs"]);

            var deck = await engine.ExecuteToolAsync("b_test", "deckcraft", "slide.add", """{"slide":"Q4 Architecture"}""", ct);
            Assert.True(deck.Ok);
            Assert.Equal("Q4 Architecture", deck.Data?["section"]);

            var cad = await engine.ExecuteToolAsync("b_test", "cadcraft", "solid.extrude", """{"name":"Bracket-A"}""", ct);
            Assert.True(cad.Ok);
            Assert.Equal("Bracket-A", cad.Data?["target"]);
        }
        finally
        {
            if (Directory.Exists(root)) { Directory.Delete(root, recursive: true); }
        }
    }
}
