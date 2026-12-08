namespace IntoChat.OS.Modules.Apps.Tests.Unit;

// The host shows an app the way the app's manifest says: title, icon and side-panel width come from the manifest, never from the app's name.
public sealed class ShippedManifestsFacts
{
    private static AppManifest Manifest(string title, string? icon = null, double? side = null, bool studio = false, AppOperation[]? ops = null)
        => new(title, "d", ops ?? [], [], [], icon, SideWidth: side, Studio: studio);

    private static ShippedManifests Sample() => new(new Dictionary<string, AppManifest>(StringComparer.Ordinal)
    {
        ["sample"] = Manifest("Sample Studio", "palette", 301d, studio: true, ops: [new("edit", "Edit")]),
        ["glyph"] = Manifest("Glyph", "icon.svg"),
        ["photocraft"] = Manifest("PhotoCraft", "image", studio: true, ops: [new("edit", "Edit")]),
        ["filmcraft"] = Manifest("FilmCraft", "film", studio: true, ops: [new("edit", "Edit")]),
        ["data"] = Manifest("Data Studio", "grid", studio: true, ops: [new("query", "Query")]),
        ["markdraw"] = Manifest("Markdraw", "grid", studio: true, ops: []),
        ["creator"] = Manifest("Creator", "grid", studio: false, ops: [new("edit", "Edit")]),
    });

    [Fact]
    public void ATitleAndIconComeFromTheManifest()
    {
        var manifests = Sample();
        Assert.Equal("Sample Studio", manifests.Title("sample"));
        Assert.Equal("palette", manifests.Icon("sample"));
        Assert.Equal("Glyph", manifests.Title("glyph"));
        Assert.Equal("grid", manifests.Icon("glyph"));
        Assert.Equal("Unknown", manifests.Title("unknown"));
        Assert.Equal("grid", manifests.Icon("unknown"));
    }

    [Fact]
    public void ASideWidthComesFromTheManifestElseTheShellDefault()
    {
        Assert.Equal(301d, ShippedManifests.SideWidth(Manifest("t", side: 301d)));
        Assert.Equal(ShippedManifests.DefaultSideWidth, ShippedManifests.SideWidth(Manifest("t")));
    }

    [Fact]
    public void InoTurnRouteHints_BoundaryAndAdversarialInputs_ResolvesExpectedStudioApp()
    {
        var sample = Sample();
        (string Hint, string? Expected)[] cases =
        [
            ("routed:photocraft.edit", "photocraft"), ("routed:photocraft.canvas", "photocraft"),
            ("routed:photocraft.removeBackground", "photocraft"), ("routed:photocraft.", "photocraft"),
            ("routed:filmcraft.timeline", "filmcraft"), ("routed:filmcraft.render", "filmcraft"),
            ("routed:filmcraft.", "filmcraft"), ("routed:photocraft", null), ("routed:filmcraft", null),
            ("routed:photocrafting.edit", null), ("routed:filmcrafty.cut", null),
            ("routed:PHOTOCRAFT.edit", null), ("ROUTED:photocraft.edit", null),
            ("routed:markdraw.", null), ("routed:data.query", null), ("routed:creator.edit", null),
            ("", null), ("   ", null), ("routed:", null), ("routed:photocraft/../../bin", null),
            ("routed:photocraft.'; DROP TABLE apps; --", "photocraft"),
        ];
        foreach (var (hint, expected) in cases)
        {
            Assert.Equal(expected, sample.StudioFor(hint));
        }
    }
}
