using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.UI.Internal.Shell;

namespace IntoChat.Tests.Unit.Modules.Chat;

public sealed class ChatHyperlinkAndCommandCenterFacts
{
    [Fact]
    public async Task CommandCenterSearchFindsRegisteredArtCraftGridCraftStudio()
    {
        ScreenPackageRegistry.RegisterTile(
            "gridcraft",
            static () => new AppTile(
                "gridcraft",
                "GridCraft",
                "gridcraft",
                "Workspace",
                null,
                default,
                "compiled",
                "High-Performance Spreadsheet & Pivot Engine (.csv, .xlsx, .xls, .ods, .tsv)",
                "ArtCraft",
                "1.6.0",
                Window: new WindowSpec(Role: WindowRole.Studio)));

        var screen = new CommandCenterScreen();
        await screen.OnActivateAsync(TestContext.Current.CancellationToken);
        await screen.OnSearch(new CommandCenterSearch("grid"));

        var pub = await screen.Read();
        Assert.NotNull(pub);
        var json = pub!.View.GetRawText();
        Assert.Contains("\"key\":\"row:app-gridcraft\"", json, StringComparison.Ordinal);
        Assert.Contains("\"title\":\"GridCraft\"", json, StringComparison.Ordinal);
        Assert.Contains("\"arg\":\"gridcraft\"", json, StringComparison.Ordinal);
    }
}
