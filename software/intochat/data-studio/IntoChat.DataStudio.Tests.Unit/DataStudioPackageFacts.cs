using IntoChat.Apps.WorkspaceApps;

namespace IntoChat.DataStudio.Tests.Unit;

public sealed class DataStudioPackageFacts
{
    [Fact]
    public async Task EngineImportsCsvQueriesAndAppRenders()
    {
        var engine = new DataStudioEngine();
        var ct = TestContext.Current.CancellationToken;
        await engine.ImportCsv("sales", "region,total\nEU,42\nUS,58", ct);
        var result = await engine.Query("SELECT * FROM sales", ct);
        var app = new DataStudioApp();

        Assert.Equal(2, result.Rows.Length);
        Assert.NotNull(app.Render());
        Assert.Equal("data-studio", DataStudioPackage.SoftwareId.Name);
    }
}
