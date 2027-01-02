using System.Net;
using System.Net.Http.Headers;
using System.Text;
using IntoChat.Capabilities.Identity;
using IntoChat.Runtime;
using IntoChat.Sdk.Tools;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace IntoChat.Tests.Integration.Security;

// /mcp/{software} serves one piece of software's own tools, schemas, text and images, behind the same door as /mcp.
// Software that runs things on this computer also refuses web pages and relayed callers.
public sealed class SoftwareMcpProxyFacts(SoftwareMcpProxyFacts.ProxyFixture fixture) : IClassFixture<SoftwareMcpProxyFacts.ProxyFixture>
{
    private static readonly byte[] Pixels = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private EdgeKernelHarness Host => fixture.Host;

    [Fact]
    public async Task SoftwareRoute_ListsOnlyThatSoftwaresToolsWithTheirSchemas()
    {
        foreach (var path in new[] { "/mcp/sketch", $"/brains/{Host.Scope}/mcp/sketch" })
        {
            await using var client = await ClientAsync(path);

            var tool = Assert.Single(await client.ListToolsAsync(cancellationToken: Ct));

            Assert.Equal("draw", tool.Name);
            Assert.Equal("Draws a shape.", tool.Description);
            Assert.Equal("string", tool.JsonSchema.GetProperty("properties").GetProperty("shape").GetProperty("type").GetString());
        }
    }

    [Fact]
    public async Task SoftwareRoute_PassesArgumentsInAndTextAndImagesOut()
    {
        await using var client = await ClientAsync("/mcp/sketch");

        var result = await client.CallToolAsync("draw", new Dictionary<string, object?> { ["shape"] = "circle" }, cancellationToken: Ct);

        Assert.NotEqual(true, result.IsError);
        Assert.Equal($$"""{{Host.Scope}}:draw:{"shape":"circle"}""", Assert.Single(result.Content.OfType<TextContentBlock>()).Text);
        var image = Assert.Single(result.Content.OfType<ImageContentBlock>());
        Assert.Equal("image/png", image.MimeType);
        Assert.Equal(Pixels, image.DecodedData.ToArray());
    }

    [Fact]
    public async Task SoftwareRoute_ReportsASoftwareFailureAsAnError()
    {
        await using var client = await ClientAsync("/mcp/sketch");

        var result = await client.CallToolAsync("erase", new Dictionary<string, object?>(), cancellationToken: Ct);

        Assert.True(result.IsError);
        Assert.Contains("no tool 'erase'", Assert.Single(result.Content.OfType<TextContentBlock>()).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnknownSoftware_IsNotFound()
    {
        using var root = await InitializeAsync("/mcp/no-such-software");
        using var brain = await InitializeAsync($"/brains/{Host.Scope}/mcp/no-such-software");
        using var unknownBrain = await InitializeAsync("/brains/no-such-brain/mcp/sketch");

        Assert.Equal(HttpStatusCode.NotFound, root.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, brain.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknownBrain.StatusCode);
    }

    [Fact]
    public async Task RelayedRequests_StayRefused()
    {
        using var relayed = await InitializeAsync("/mcp/sketch", ("X-Forwarded-For", "203.0.113.42"));

        Assert.Equal(HttpStatusCode.Unauthorized, relayed.StatusCode);
    }

    [Fact]
    public async Task SoftwareThatActsOnThisComputer_ServesLocalAgentsButNotWebPages()
    {
        await using var client = await ClientAsync("/mcp/workbench");
        Assert.Single(await client.ListToolsAsync(cancellationToken: Ct));
        var ran = await client.CallToolAsync("draw", new Dictionary<string, object?>(), cancellationToken: Ct);
        Assert.NotEqual(true, ran.IsError);

        using var page = await InitializeAsync("/mcp/workbench", ("Origin", "https://evil.example"));
        using var rebound = await InitializeAsync("/mcp/workbench", ("Host", "evil.example"));
        using var local = await InitializeAsync("/mcp/workbench", ("Origin", "http://localhost:5000"));

        Assert.Equal(HttpStatusCode.Forbidden, page.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, rebound.StatusCode);
        Assert.Equal(HttpStatusCode.OK, local.StatusCode);
    }

    [Fact]
    public async Task MainMcp_KeepsItsOwnTools_AndSaysWhichSoftwareHasAServer()
    {
        await using var client = await ClientAsync("/mcp");
        var tools = await client.ListToolsAsync(cancellationToken: Ct);
        Assert.Contains(tools, static t => t.Name == "neurons_context");
        Assert.DoesNotContain(tools, static t => t.Name == "draw");

        var listed = await client.CallToolAsync("software_mcp_list", new Dictionary<string, object?>(), cancellationToken: Ct);

        var text = Assert.Single(listed.Content.OfType<TextContentBlock>()).Text;
        Assert.Contains("\"/mcp/sketch\"", text, StringComparison.Ordinal);
        Assert.Contains("\"/mcp/figcraft\"", text, StringComparison.Ordinal);
        Assert.Contains("\"/mcp/passenger\"", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FigCraftToolsList_IsTheRealOne()
    {
        await using var client = await ClientAsync("/mcp");

        var listed = await client.CallToolAsync("artcraft_tools_list", new Dictionary<string, object?> { ["studio"] = "figcraft" }, cancellationToken: Ct);

        var text = Assert.Single(listed.Content.OfType<TextContentBlock>()).Text;
        Assert.Contains("\"run_command\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain("doc_inspect", text, StringComparison.Ordinal);
    }

    private Task<McpClient> ClientAsync(string path)
        => McpClient.CreateAsync(
            new HttpClientTransport(
                new HttpClientTransportOptions { Endpoint = new Uri(Host.BaseAddress, path), TransportMode = HttpTransportMode.StreamableHttp },
                new HttpClient(),
                ownsHttpClient: true),
            cancellationToken: Ct);

    private async Task<HttpResponseMessage> InitializeAsync(string path, params (string Name, string Value)[] headers)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(
                """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{"name":"test","version":"1"}}}""",
                Encoding.UTF8,
                "application/json"),
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        foreach (var (name, value) in headers) { request.Headers.TryAddWithoutValidation(name, value); }
        return await Host.Client.SendAsync(request, Ct);
    }

    private sealed class SketchServer(string name, bool local) : ISoftwareMcpServer
    {
        public string Name => name;

        public string Title => "Sketch";

        public bool RequiresLocalMachine => local;

        public Task<IReadOnlyList<ToolDescriptor>> ListToolsAsync(BrainId brain, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<ToolDescriptor>>(
                [new("draw", "Draw", "Draws a shape.", """{"type":"object","properties":{"shape":{"type":"string"}}}""", false)]);

        public Task<ToolResult> CallToolAsync(BrainId brain, string tool, string argumentsJson = "{}", CancellationToken ct = default)
            => tool == "draw"
                ? Task.FromResult(new ToolResult(false, $"{brain.Value}:{tool}:{argumentsJson}", [new ToolBlob("image/png", Convert.ToBase64String(Pixels))]))
                : throw new InvalidOperationException($"Sketch has no tool '{tool}'.");
    }

    public sealed class ProxyFixture : IAsyncLifetime
    {
        internal EdgeKernelHarness Host { get; private set; } = null!;

        public async ValueTask InitializeAsync()
            => Host = await EdgeKernelHarness.StartAsync(
                CancellationToken.None,
                builder => builder.Services
                    .AddSingleton<ISoftwareMcpServer>(new SketchServer("sketch", local: false))
                    .AddSingleton<ISoftwareMcpServer>(new SketchServer("workbench", local: true)),
                settings: new Dictionary<string, string?> { [CallerAuthOptions.SectionName + ":TrustLoopbackAgents"] = "true" });

        public async ValueTask DisposeAsync()
        {
            if (Host is not null) { await Host.DisposeAsync(); }
        }
    }
}
