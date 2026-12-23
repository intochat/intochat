using IntoChat.Modules.ArtCraft;

namespace IntoChat.Modules.Apps.Tests.Unit;

// Every retired first-party name and every ArtCraft studio resolves through the one alias table, and a name the table
// has already normalized stays put (a stored tab is never rewritten into a second alias).
public sealed class AppAliasesFacts
{
    [Fact]
    public void EveryRetiredAndArtCraftNameResolvesToACurrentIdAndNormalizeIsIdempotent()
    {
        (string Id, string CurrentId, string ScreenId)[] named =
        [
            ("widgetbook", "gallery", "app.gallery"),
            ("uikit", "gallery", "app.gallery"),
            ("vault", "settings", "app.settings"),
            ("engineer-workbench", "engineer", "app.engineer"),
            ("swe-board", "engineer", "app.engineer"),
            ("swe-arch", "engineer", "app.engineer"),
            ("swe-dev", "engineer", "app.engineer"),
            ("swe-qa", "engineer", "app.engineer"),
            ("orleans", "devui", "app.devui"),
            ("apps", "marketplace", "app.marketplace"),
            ("artcraft", "figcraft", "app.figcraft"),
        ];

        foreach (var (id, currentId, screenId) in named)
        {
            Assert.Equal(currentId, AppAliases.Normalize(id));
            Assert.Equal(screenId, AppAliases.ScreenAlias(id));
        }

        Assert.True(AppAliases.IsRetired("widgetbook"));
        Assert.False(AppAliases.IsRetired("uikit"));
        Assert.True(AppAliases.IsRetired("calculator"));
        Assert.True(AppAliases.IsRetired("vault"));
        Assert.True(AppAliases.IsRetired("artcraft"));
        Assert.All(["engineer-workbench", "swe-board", "swe-arch", "swe-dev", "swe-qa", "orleans"], id => Assert.True(AppAliases.IsRetired(id)));
        Assert.False(AppAliases.IsRetired("apps"));

        foreach (var studio in ArtCraftCatalog.All.Where(s => s.Id != ArtCraftCatalog.HubId))
        {
            Assert.Equal(studio.Id, AppAliases.Normalize(studio.Id));
            Assert.Equal("app." + studio.Id, AppAliases.ScreenAlias(studio.Id));
        }

        // The catalog's own legacy aliases resolve through the same table.
        Assert.Equal("filmcraft", AppAliases.Normalize("videocraft"));
        Assert.Equal("app.filmcraft", AppAliases.ScreenAlias("videocraft"));

        // Normalize is idempotent over every id the table knows and every id it resolves to.
        IEnumerable<string> known =
        [
            .. named.Select(entry => entry.Id),
            .. named.Select(entry => entry.CurrentId),
            .. named.Select(entry => entry.ScreenId),
            .. ArtCraftCatalog.All.Select(studio => studio.Id),
        ];
        Assert.All(known, id =>
        {
            var once = AppAliases.Normalize(id);
            Assert.Equal(once, AppAliases.Normalize(once));
        });
    }
}
