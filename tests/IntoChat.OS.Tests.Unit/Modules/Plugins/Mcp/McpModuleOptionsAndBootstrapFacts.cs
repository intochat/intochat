using System.Text.Json;
using DigitalBrain;
using IntoChat.OS.Kernel;
using IntoChat.OS.Modules.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Mcp.Tests.Unit;

public sealed class McpModuleOptionsAndBootstrapFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void ValidateAcceptsStdioServerWithoutUrlAndWithStdioUrl()
    {
        var options = new McpModuleOptions
        {
            Servers = new(StringComparer.OrdinalIgnoreCase)
            {
                ["rea"] = new()
                {
                    Title = "REA",
                    Command = "node",
                    Arguments = ["scripts/rea.mjs", "mcp"],
                    WorkingDirectory = @"E:\projects\IntoTeamwork\rea",
                },
                ["rea-explicit"] = new()
                {
                    Url = "stdio://rea",
                    Command = "node",
                    Arguments = ["scripts/rea.mjs", "mcp"],
                },
                ["disabled-empty"] = new()
                {
                    Enabled = false,
                },
            },
        };

        options.Validate();
    }

    [Fact]
    public void ValidateRejectsStdioServerWithNonStdioUrl()
    {
        var options = new McpModuleOptions
        {
            Servers = new(StringComparer.OrdinalIgnoreCase)
            {
                ["rea"] = new()
                {
                    Url = "https://example.test/mcp",
                    Command = "node",
                },
            },
        };

        Assert.Throws<ArgumentException>(options.Validate);
    }

    [Fact]
    public void ValidateRejectsStdioServerWithNullArgument()
    {
        var options = new McpModuleOptions
        {
            Servers = new(StringComparer.OrdinalIgnoreCase)
            {
                ["rea"] = new()
                {
                    Command = "node",
                    Arguments = ["scripts/rea.mjs", null!],
                },
            },
        };

        Assert.Throws<ArgumentException>(options.Validate);
    }

    [Fact]
    public void ValidateStillRejectsHttpServerWithMissingUrl()
    {
        var options = new McpModuleOptions
        {
            Servers = new(StringComparer.OrdinalIgnoreCase)
            {
                ["broken"] = new()
                {
                    Url = "",
                },
            },
        };

        Assert.Throws<ArgumentException>(options.Validate);
    }

    [Fact]
    public async Task BootstrapSeedsStdioServerConfigIntoToolConnection()
    {
        var connection = new StubMcpToolConnection();
        var options = global::Microsoft.Extensions.Options.Options.Create(new McpModuleOptions
        {
            Servers = new(StringComparer.OrdinalIgnoreCase)
            {
                ["rea"] = new()
                {
                    Title = "REA",
                    Command = "node",
                    Arguments = ["scripts/rea.mjs", "mcp"],
                    WorkingDirectory = @"E:\projects\IntoTeamwork\rea",
                    AllowedTools = ["inspect"],
                    ConfirmationMode = McpConfirmationMode.Changes,
                },
            },
        });
        var services = new ServiceCollection().BuildServiceProvider();
        var brains = new StubBrainObserver(["owner"]);

        using var bootstrap = new McpServersBootstrap(
            services,
            options,
            lifetime: null,
            brains: brains,
            resolveToolConnection: _ => connection,
            retryBackoff: TimeSpan.FromMilliseconds(1));

        await bootstrap.StartAsync(Ct);
        await bootstrap.WaitForCompletionAsync(Ct);

        Assert.NotNull(connection.LastConfig);
        Assert.Equal("stdio://node/", connection.LastConfig!.Url);
        Assert.Equal("REA", connection.LastConfig.Title);
        Assert.Equal("node", connection.LastConfig.Command);
        Assert.Equal(["scripts/rea.mjs", "mcp"], connection.LastConfig.Arguments!);
        Assert.Equal(@"E:\projects\IntoTeamwork\rea", connection.LastConfig.WorkingDirectory);
        Assert.Equal(["inspect"], connection.LastConfig.AllowedTools!);
        Assert.Equal(McpConfirmationMode.Changes, connection.LastConfig.ConfirmationMode);
    }

    [Fact]
    public async Task StdioSessionListsToolsFromLocalReaServerWhenPresent()
    {
        const string reaDir = @"E:\projects\IntoTeamwork\rea";
        if (!File.Exists(Path.Combine(reaDir, "dist", "mcp", "main.js"))) { return; }

        await using var session = new McpClientSession();
        var endpoint = McpClientSession.ValidateEndpoint("", "node");
        var tools = await session.ListToolsAsync(
            endpoint,
            (_, ct) => session.CreateStdioClientAsync("REA", "node", ["scripts/rea.mjs", "mcp"], reaDir, ct),
            Ct);

        Assert.NotEmpty(tools);
    }

    private sealed class StubBrainObserver(string[] brains) : IBrainObserver
    {
        public Task<string[]> Brains(CancellationToken cancellationToken = default) => Task.FromResult(brains);
        public IAsyncEnumerable<BrainInstance> Instances<T>(CancellationToken cancellationToken) where T : class => throw new NotImplementedException();
        public IAsyncEnumerable<BrainInstance> Instances(string? type, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<BrainType[]> Types(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<ObservedWire[]> Wires(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public IAsyncEnumerable<SignalDelivery> Deliveries(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<JsonElement?> State(NeuronId id, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class StubMcpToolConnection : IMcpToolConnection
    {
        public McpConnectionConfig? LastConfig { get; private set; }

        public Task<McpServerState> ConnectServer(McpConnectionConfig config, CancellationToken ct = default)
        {
            LastConfig = config;
            return Task.FromResult(new McpServerState(
                config.Title ?? "",
                config.Url,
                Connected: true,
                Tools: [],
                Error: null,
                RefreshedAt: DateTimeOffset.UtcNow,
                AllowedTools: config.AllowedTools,
                ConfirmationMode: config.ConfirmationMode));
        }

        public Task<McpServerState> Configure(McpConnectionConfig config, CancellationToken ct = default) => ConnectServer(config, ct);
        public Task DisconnectServer(CancellationToken ct = default) => Task.CompletedTask;
        public Task<McpServerState> ReadState(CancellationToken ct = default)
            => Task.FromResult(new McpServerState("", "", Connected: false, Tools: [], Error: null, RefreshedAt: null));
        public Task<IReadOnlyList<ToolDescriptor>> Search(string query, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<ToolDescriptor>>([]);
        public Task<bool> Validate(string tool, JsonElement args, CancellationToken ct = default) => Task.FromResult(false);
        public Task<IReadOnlyList<string>> List() => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<ToolSet> Tools(CancellationToken ct = default) => Task.FromResult(new ToolSet("mcp", []));
        public Task<ToolResult> Run(string tool, string arguments, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<JsonElement> Run(string tool, JsonElement args, CancellationToken ct = default) => throw new NotImplementedException();
    }
}
