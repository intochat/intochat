using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Capabilities.Storage;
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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;

namespace IntoChat.OS.Tests.Unit.Modules.Plugins.ArtCraft;

public sealed partial class ArtCraftMcpToolsFacts
{
    private static readonly IServiceProvider EdgeServices = new ServiceCollection()
        .AddSingleton(TestEdge.Authority)
        .AddSingleton(TestEdge.Callers)
        .BuildServiceProvider();

    private static ArtCraftTools CreateToolsWithDisk(
        string rootDir,
        TestOS os,
        bool returnError = false,
        RecordingNotifier? notifier = null)
    {
        var brainId = new BrainId(Owner);
        var fakeOps = new FakeOperations();
        var diskStorage = new ConfinedDiskStorage(() => [new LocalRoot("workspace", rootDir)], operations: fakeOps);
        var broker = new FakeCapabilityBroker()
            .Register<IStorage>(diskStorage, new NeuronId(brainId, "local-cloud", "main").ToString(), "Workspace");

        var proxies = new FakeNeuronProxies()
            .Register<IArtCraftStudio>(new NeuronId(brainId, "artcraft.studio", IArtCraftStudio.StudioKey), new FakeArtCraftStudio { ReturnError = returnError })
            .Register<IMcpToolConnection>(IMcpToolConnection.NeuronIdOf(brainId, "effectcraft"), new FakeToolConnection());

        return new ArtCraftTools(
            proxies,
            CreateCaller(Owner, os),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ArtCraftTools>.Instance,
            broker,
            fakeOps,
            Options.Create(new ArtCraftModuleOptions { Host = true, BaseUrl = "http://localhost:8000" }),
            notifier);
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
