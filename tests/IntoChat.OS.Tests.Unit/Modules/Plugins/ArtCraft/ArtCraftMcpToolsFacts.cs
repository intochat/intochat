using System.Text;
using DigitalBrain;
using DigitalBrain.Testing;
using IntoChat.OS.Kernel.Mcp.Tools;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.Modules.Mcp;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;

namespace IntoChat.OS.Tests.Unit.Modules.Plugins.ArtCraft;

public sealed partial class ArtCraftMcpToolsFacts
{
    private const string Guest = "try-0a1b2c3d4e5f";
    private const string Owner = "owner";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void ArtCraftModuleDoesNotEagerlySeedFifteenStartupMcpConnections()
    {
        var services = new ServiceCollection();
        services.AddSingleton(Options.Create(new ArtCraftModuleOptions
        {
            Host = true,
            BaseUrl = "http://localhost:8000",
        }));
        ArtCraftModule.ConfigureServices(services, new ConfigurationBuilder().Build());
        using var provider = services.BuildServiceProvider();

        Assert.Empty(provider.GetServices<IMcpConnectionSeedProvider>());
    }

    [Fact]
    public void ArtCraftOptionsResolvesAllFifteenUpstreamStudiosLazilyWhenHosted()
    {
        var opts = new ArtCraftModuleOptions { Host = true, BaseUrl = "http://localhost:8000" };
        var resolved = ArtCraftCatalog.All
            .Where(static d => d.HasUpstreamMcp)
            .Select(d => (d.Id, Url: opts.ResolveMcpUrl(d.Studio)))
            .Where(static x => x.Url is not null)
            .ToArray();

        Assert.Equal(15, resolved.Length);
        Assert.Contains(resolved, s => s.Id == "figcraft" && s.Url == "http://localhost:8000/servers/figcraft/mcp");
        Assert.Contains(resolved, s => s.Id == "effectcraft" && s.Url == "http://localhost:8000/servers/effectcraft/mcp");
        Assert.Contains(resolved, s => s.Id == "vectorcraft" && s.Url == "http://localhost:8000/servers/vectorcraft/mcp");
    }

    [Fact]
    public async Task ArtCraftToolsListsStudiosToolsCallsStudioAndStagesWorkspaceFilesWithoutIno()
    {
        await using var os = DigitalBrain.Testing.TestOS.Local();
        var rootDir = Directory.CreateTempSubdirectory("artcraft-tools-facts-").FullName;
        try
        {
            var notifier = new RecordingNotifier();
            var tools = CreateToolsWithDisk(rootDir, os, notifier: notifier);
            await AssertListStudiosAndToolsAsync(tools);
            await AssertCallStudioToolNotificationsAsync(tools, notifier);
            await AssertWorkspaceStageAndListAsync(tools, notifier);
        }
        finally
        {
            Directory.Delete(rootDir, recursive: true);
        }
    }

    [Fact]
    public async Task ArtCraftToolsPropagatesUpstreamIsErrorAndReportsReadTruncation()
    {
        await using var os = DigitalBrain.Testing.TestOS.Local();
        var rootDir = Directory.CreateTempSubdirectory("artcraft-tools-hardening-").FullName;
        try
        {
            var tools = CreateToolsWithDisk(rootDir, os, returnError: true);
            await AssertUpstreamErrorPropagatesAsync(tools);
            await AssertReadTruncatesAtSixteenMebibytesAsync(tools, rootDir);
        }
        finally
        {
            Directory.Delete(rootDir, recursive: true);
        }
    }

    [Fact]
    public async Task ArtCraftToolsRefusesGuestSessions()
    {
        await using var os = DigitalBrain.Testing.TestOS.Local();
        var tools = new ArtCraftTools(
            new FakeNeuronProxies(),
            CreateCaller(Guest, os),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ArtCraftTools>.Instance);

        var result = await tools.ListStudios(Ct);

        Assert.True(result.IsError);
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        Assert.Contains("UnauthorizedAccessException", text, StringComparison.Ordinal);
    }

    private static async Task AssertListStudiosAndToolsAsync(ArtCraftTools tools)
    {
        var listResult = await tools.ListStudios(Ct);
        Assert.NotEqual(true, listResult.IsError);
        using var studiosDoc = ParseTextJson(listResult);
        Assert.Equal("/workspaces/brains/owner/workspace", studiosDoc.RootElement.GetProperty("containerWorkspaceRoot").GetString());
        Assert.True(studiosDoc.RootElement.GetProperty("studios").GetArrayLength() >= 16);

        var toolsResult = await tools.ListStudioTools("effectcraft", "render", Ct);
        Assert.NotEqual(true, toolsResult.IsError);
        using var toolsDoc = ParseTextJson(toolsResult);
        var studioTools = toolsDoc.RootElement.GetProperty("tools");
        Assert.Single(studioTools.EnumerateArray());
        Assert.Equal("render_preview", studioTools[0].GetProperty("name").GetString());
    }

    private static async Task AssertCallStudioToolNotificationsAsync(ArtCraftTools tools, RecordingNotifier notifier)
    {
        var callResult = await tools.CallStudioTool("effectcraft", "command_run", "{\"id\":\"vfx.vortex\"}", "/work/vfx/vortex.ecproj", Ct);
        Assert.NotEqual(true, callResult.IsError);
        Assert.Equal(("owner", "effectcraft", "/work/vfx/vortex.ecproj"), Assert.Single(notifier.Notifications));

        var autoCallResult = await tools.CallStudioTool("gridcraft", "execute_command", "{\"doc\":\"/work/sheets/sales.csv\",\"command\":\"add_col\"}", null, Ct);
        Assert.NotEqual(true, autoCallResult.IsError);
        Assert.Equal(2, notifier.Notifications.Count);
        Assert.Equal(("owner", "gridcraft", "/work/sheets/sales.csv"), notifier.Notifications[1]);
    }

    private static async Task AssertWorkspaceStageAndListAsync(ArtCraftTools tools, RecordingNotifier notifier)
    {
        var payloadBytes = Encoding.UTF8.GetBytes("{\"layers\":[\"accretion\",\"rainbow_wake\"]}");
        var writeResult = await tools.WriteWorkspaceFile("vfx/sub/vortex.ecproj", base64Content: Convert.ToBase64String(payloadBytes), cancellationToken: Ct);
        Assert.NotEqual(true, writeResult.IsError);
        using var writeDoc = ParseTextJson(writeResult);
        Assert.Equal("/work/vfx/sub/vortex.ecproj", writeDoc.RootElement.GetProperty("storedPath").GetString());
        Assert.Equal("/workspaces/brains/owner/workspace/vfx/sub/vortex.ecproj", writeDoc.RootElement.GetProperty("containerPath").GetString());
        Assert.Equal("effectcraft", writeDoc.RootElement.GetProperty("studioId").GetString());
        Assert.Equal(3, notifier.Notifications.Count);

        var readResult = await tools.ReadWorkspaceFile("/work/vfx/sub/vortex.ecproj", asBase64: false, cancellationToken: Ct);
        Assert.NotEqual(true, readResult.IsError);
        using var readDoc = ParseTextJson(readResult);
        Assert.Equal("{\"layers\":[\"accretion\",\"rainbow_wake\"]}", readDoc.RootElement.GetProperty("utf8Text").GetString());
        Assert.False(readDoc.RootElement.GetProperty("truncated").GetBoolean());
        await AssertWorkspaceFolderErrorsAsync(tools);
    }

    private static async Task AssertWorkspaceFolderErrorsAsync(ArtCraftTools tools)
    {
        var folderList = await tools.ListWorkspace("vfx/sub", Ct);
        Assert.NotEqual(true, folderList.IsError);
        using var folderDoc = ParseTextJson(folderList);
        Assert.Single(folderDoc.RootElement.GetProperty("entries").EnumerateArray());

        var missingList = await tools.ListWorkspace("vfx/does-not-exist", Ct);
        Assert.True(missingList.IsError);
        Assert.Contains("DirectoryNotFoundException", Assert.IsType<TextContentBlock>(Assert.Single(missingList.Content)).Text, StringComparison.Ordinal);

        var fileAsFolderList = await tools.ListWorkspace("vfx/sub/vortex.ecproj", Ct);
        Assert.True(fileAsFolderList.IsError);
        Assert.Contains("is a file, not a folder", Assert.IsType<TextContentBlock>(Assert.Single(fileAsFolderList.Content)).Text, StringComparison.Ordinal);
    }

    private static async Task AssertUpstreamErrorPropagatesAsync(ArtCraftTools tools)
    {
        var errCall = await tools.CallStudioTool("effectcraft", "command_run", "{}", cancellationToken: Ct);
        Assert.True(errCall.IsError);
        using var errDoc = ParseTextJson(errCall);
        Assert.True(errDoc.RootElement.GetProperty("isError").GetBoolean());
        Assert.Contains("upstream-error", errDoc.RootElement.GetProperty("text").GetString(), StringComparison.Ordinal);
    }

    private static async Task AssertReadTruncatesAtSixteenMebibytesAsync(ArtCraftTools tools, string rootDir)
    {
        const int maxReadBytes = 16 * 1024 * 1024;
        var largePath = Path.Combine(rootDir, "large.bin");
        await using (var fs = new FileStream(largePath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.SetLength(maxReadBytes + 64);
        }

        var readResult = await tools.ReadWorkspaceFile("large.bin", asBase64: true, cancellationToken: Ct);
        Assert.NotEqual(true, readResult.IsError);
        using var readDoc = ParseTextJson(readResult);
        Assert.True(readDoc.RootElement.GetProperty("truncated").GetBoolean());
        Assert.Equal(maxReadBytes, readDoc.RootElement.GetProperty("byteLength").GetInt64());
    }
}
