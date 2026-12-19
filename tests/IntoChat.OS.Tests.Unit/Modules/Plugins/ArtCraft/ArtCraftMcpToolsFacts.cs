using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Operations;
using DigitalBrain.Testing;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Kernel.Mcp;
using IntoChat.OS.Kernel.Mcp.Tools;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.LocalDisk;
using IntoChat.OS.Modules.Mcp;
using IntoChat.OS.Modules.Tools;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;

namespace IntoChat.OS.Tests.Unit.Modules.Plugins.ArtCraft;

public sealed class ArtCraftMcpToolsFacts
{
    private const string Guest = "try-0a1b2c3d4e5f";
    private const string Owner = "owner";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly IServiceProvider EdgeServices = new ServiceCollection()
        .AddSingleton(TestEdge.Authority)
        .AddSingleton(TestEdge.Callers)
        .BuildServiceProvider();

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
        var opts = new ArtCraftModuleOptions
        {
            Host = true,
            BaseUrl = "http://localhost:8000",
        };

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
        await using var os = TestOS.Local();
        var rootDir = Directory.CreateTempSubdirectory("artcraft-tools-facts-").FullName;
        try
        {
            var brainId = new BrainId(Owner);
            var fakeOps = new FakeOperations();
            var diskStorage = new ConfinedDiskStorage(() => [new LocalRoot("workspace", rootDir)], operations: fakeOps);
            var broker = new FakeCapabilityBroker()
                .Register<IStorage>(diskStorage, new NeuronId(brainId, "local-cloud", "main").ToString(), "Workspace");

            var fakeStudio = new FakeArtCraftStudio();
            var fakeConnection = new FakeToolConnection();
            var proxies = new FakeNeuronProxies()
                .Register<IArtCraftStudio>(new NeuronId(brainId, "artcraft.studio", IArtCraftStudio.StudioKey), fakeStudio)
                .Register<IMcpToolConnection>(IMcpToolConnection.NeuronIdOf(brainId, "effectcraft"), fakeConnection);

            var notifier = new RecordingNotifier();
            var tools = new ArtCraftTools(
                proxies,
                CreateCaller(Owner, os),
                Microsoft.Extensions.Logging.Abstractions.NullLogger<ArtCraftTools>.Instance,
                broker,
                fakeOps,
                Options.Create(new ArtCraftModuleOptions { Host = true, BaseUrl = "http://localhost:8000" }),
                notifier);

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

            var callResult = await tools.CallStudioTool("effectcraft", "command_run", "{\"id\":\"vfx.vortex\"}", "/work/vfx/vortex.ecproj", Ct);
            Assert.NotEqual(true, callResult.IsError);
            Assert.Equal(("owner", "effectcraft", "/work/vfx/vortex.ecproj"), Assert.Single(notifier.Notifications));

            var payloadBytes = Encoding.UTF8.GetBytes("{\"layers\":[\"accretion\",\"rainbow_wake\"]}");
            var writeResult = await tools.WriteWorkspaceFile("vfx/sub/vortex.ecproj", base64Content: Convert.ToBase64String(payloadBytes), cancellationToken: Ct);
            Assert.NotEqual(true, writeResult.IsError);
            using var writeDoc = ParseTextJson(writeResult);
            Assert.Equal("/work/vfx/sub/vortex.ecproj", writeDoc.RootElement.GetProperty("storedPath").GetString());
            Assert.Equal("/workspaces/brains/owner/workspace/vfx/sub/vortex.ecproj", writeDoc.RootElement.GetProperty("containerPath").GetString());
            Assert.Equal("effectcraft", writeDoc.RootElement.GetProperty("studioId").GetString());
            Assert.Equal(2, notifier.Notifications.Count);

            var readResult = await tools.ReadWorkspaceFile("/work/vfx/sub/vortex.ecproj", asBase64: false, cancellationToken: Ct);
            Assert.NotEqual(true, readResult.IsError);
            using var readDoc = ParseTextJson(readResult);
            Assert.Equal("{\"layers\":[\"accretion\",\"rainbow_wake\"]}", readDoc.RootElement.GetProperty("utf8Text").GetString());
            Assert.False(readDoc.RootElement.GetProperty("truncated").GetBoolean());

            var folderList = await tools.ListWorkspace("vfx/sub", Ct);
            Assert.NotEqual(true, folderList.IsError);
            using var folderDoc = ParseTextJson(folderList);
            Assert.Single(folderDoc.RootElement.GetProperty("entries").EnumerateArray());

            // Nonexistent folder returns error instead of silent []
            var missingList = await tools.ListWorkspace("vfx/does-not-exist", Ct);
            Assert.True(missingList.IsError);
            Assert.Contains("DirectoryNotFoundException", Assert.IsType<TextContentBlock>(Assert.Single(missingList.Content)).Text, StringComparison.Ordinal);

            // File path returns error instead of silent []
            var fileAsFolderList = await tools.ListWorkspace("vfx/sub/vortex.ecproj", Ct);
            Assert.True(fileAsFolderList.IsError);
            Assert.Contains("is a file, not a folder", Assert.IsType<TextContentBlock>(Assert.Single(fileAsFolderList.Content)).Text, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(rootDir, recursive: true);
        }
    }

    [Fact]
    public async Task ArtCraftToolsPropagatesUpstreamIsErrorAndReportsReadTruncation()
    {
        await using var os = TestOS.Local();
        var rootDir = Directory.CreateTempSubdirectory("artcraft-tools-hardening-").FullName;
        try
        {
            var brainId = new BrainId(Owner);
            var fakeOps = new FakeOperations();
            var diskStorage = new ConfinedDiskStorage(() => [new LocalRoot("workspace", rootDir)], operations: fakeOps);
            var broker = new FakeCapabilityBroker()
                .Register<IStorage>(diskStorage, new NeuronId(brainId, "local-cloud", "main").ToString(), "Workspace");

            var fakeStudio = new FakeArtCraftStudio { ReturnError = true };
            var proxies = new FakeNeuronProxies()
                .Register<IArtCraftStudio>(new NeuronId(brainId, "artcraft.studio", IArtCraftStudio.StudioKey), fakeStudio);

            var tools = new ArtCraftTools(
                proxies,
                CreateCaller(Owner, os),
                Microsoft.Extensions.Logging.Abstractions.NullLogger<ArtCraftTools>.Instance,
                broker,
                fakeOps);

            // Upstream tool error must set CallToolResult.IsError = true
            var errCall = await tools.CallStudioTool("effectcraft", "command_run", "{}", cancellationToken: Ct);
            Assert.True(errCall.IsError);
            using var errDoc = ParseTextJson(errCall);
            Assert.True(errDoc.RootElement.GetProperty("isError").GetBoolean());
            Assert.Contains("upstream-error", errDoc.RootElement.GetProperty("text").GetString(), StringComparison.Ordinal);

            // File larger than 16 MiB must set truncated = true and cap byteLength at 16 MiB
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
        finally
        {
            Directory.Delete(rootDir, recursive: true);
        }
    }

    [Fact]
    public async Task ArtCraftToolsRefusesGuestSessions()
    {
        await using var os = TestOS.Local();
        var tools = new ArtCraftTools(new FakeNeuronProxies(), CreateCaller(Guest, os), Microsoft.Extensions.Logging.Abstractions.NullLogger<ArtCraftTools>.Instance);

        var result = await tools.ListStudios(Ct);

        Assert.True(result.IsError);
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        Assert.Contains("UnauthorizedAccessException", text, StringComparison.Ordinal);
    }

    private static McpCaller CreateCaller(string principal, DigitalBrain.Kernel.IBrainObserver kernel)
    {
        var http = new DefaultHttpContext
        {
            RequestServices = EdgeServices,
            User = AccountSession.SessionUser(TestEdge.Authority.Person(principal, principal, new BrainId(principal))),
        };
        return new McpCaller(
            new HttpContextAccessor { HttpContext = http },
            Options.Create(new AuthOptions { Posture = IdentityPosture.Secured }),
            kernel,
            TestEdge.Authority);
    }

    private static JsonDocument ParseTextJson(CallToolResult result)
    {
        var block = Assert.IsType<TextContentBlock>(Assert.Single(result.Content));
        return JsonDocument.Parse(block.Text);
    }

    private sealed class RecordingNotifier : IStudioDocumentNotifier
    {
        public List<(string Brain, string Studio, string Path)> Notifications { get; } = [];

        public void PublishDocumentUpdated(string brain, string studioId, string documentPath, string? revision = null)
            => Notifications.Add((brain, studioId, documentPath));
    }

    private sealed class FakeArtCraftStudio : IArtCraftStudio
    {
        private static readonly ToolDescriptor[] SampleTools =
        [
            new("command_list", "Command List", "List commands", "{\"type\":\"object\"}", true),
            new("render_preview", "Render Preview", "Render preview PNG", "{\"type\":\"object\"}", true),
        ];

        public Task<ArtCraftSession> Open(string app, CancellationToken ct = default)
        {
            var studio = StudioId.Parse(app);
            return Task.FromResult(new ArtCraftSession(studio.Value, studio.Descriptor.Title, $"owner/mcp.tool/connection/mcp/{studio.Value}", studio.Descriptor.StaticWebPath));
        }

        public Task<IReadOnlyList<ToolDescriptor>> ListTools(string app, string? filter = null, CancellationToken ct = default)
        {
            _ = StudioId.Parse(app);
            IReadOnlyList<ToolDescriptor> matched = string.IsNullOrWhiteSpace(filter)
                ? SampleTools
                : [.. SampleTools.Where(t =>
                    t.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                    || t.Title.Contains(filter, StringComparison.OrdinalIgnoreCase)
                    || t.Description.Contains(filter, StringComparison.OrdinalIgnoreCase))];
            return Task.FromResult(matched);
        }

        public bool ReturnError { get; init; }

        public Task<ToolResult> RunTool(string app, string toolName, string argsJson = "{}", CancellationToken ct = default)
            => Task.FromResult(ReturnError
                ? new ToolResult(true, $"upstream-error:{app}:{toolName}", [])
                : new ToolResult(false, $"{app}:{toolName}:{argsJson}", []));

        public Task<StudioEditResult> EditDocument(string app, string documentPath, string commandId, string paramsJson = "{}", string? outputPath = null, byte[]? inputBytes = null, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private sealed class FakeToolConnection : IMcpToolConnection
    {
        private static readonly ToolDescriptor[] SampleTools =
        [
            new("command_list", "Command List", "List commands", "{\"type\":\"object\"}", true),
            new("render_preview", "Render Preview", "Render preview PNG", "{\"type\":\"object\"}", true),
        ];

        public Task<McpServerState> ConnectServer(McpConnectionConfig config, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<McpServerState> Configure(McpConnectionConfig config, CancellationToken ct = default) => throw new NotSupportedException();
        public Task DisconnectServer(CancellationToken ct = default) => Task.CompletedTask;
        public Task<McpServerState> ReadState(CancellationToken ct = default)
            => Task.FromResult(new McpServerState("EffectCraft", "http://localhost:8000/servers/effectcraft/mcp", true, SampleTools, null, DateTimeOffset.UtcNow));
        public Task<ToolSet> Tools(CancellationToken ct = default)
            => Task.FromResult(new ToolSet("EffectCraft", SampleTools));
        public Task<ToolResult> Run(string tool, string arguments, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<string>> List() => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<JsonElement> Run(string tool, JsonElement args, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ToolDescriptor>> Search(string query, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<ToolDescriptor>>([]);
        public Task<bool> Validate(string tool, JsonElement args, CancellationToken ct = default) => Task.FromResult(true);
    }
}
