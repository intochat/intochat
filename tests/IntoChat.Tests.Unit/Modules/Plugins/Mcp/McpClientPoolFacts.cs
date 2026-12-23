using IntoChat.Capabilities.Http;
using IntoChat.Provisioning.Mcp;
using IntoChat.Software;
using ModelContextProtocol.Client;

namespace IntoChat.Tests.Unit.Modules.Plugins.Mcp;

public sealed class McpClientPoolFacts
{
    [Fact]
    public async Task GetToolsAsync_Throws_WhenSoftwareHasNoMcpEndpoint()
    {
        await using var pool = new McpClientPool(Egress.PublicOnly, allowStdio: true);
        var descriptor = new SoftwareDescriptor(new SoftwareId("intochat", "calculator"), "1.0.0");

        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => pool.GetToolsAsync(descriptor, ct: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CreateTransport_ThrowsNotSupported_ForStdioInCloudMode()
    {
        await using var pool = new McpClientPool(Egress.PublicOnly, allowStdio: false);
        var mcp = SoftwareMcp.Stdio("passenger", ["--mcp"]);

        Assert.Throws<NotSupportedException>(() => pool.CreateTransport("zaneris/passenger", mcp, null));
    }

    [Fact]
    public async Task CreateTransport_ReturnsStdioTransport_WhenStdioAllowed()
    {
        await using var pool = new McpClientPool(Egress.PublicOnly, allowStdio: true);
        var mcp = SoftwareMcp.Stdio("passenger", ["--mcp"]);

        var transport = pool.CreateTransport("zaneris/passenger", mcp, null);

        Assert.IsType<StdioClientTransport>(transport);
    }

    [Fact]
    public async Task CreateTransport_ReturnsHttpTransport_ForStreamableHttp()
    {
        await using var pool = new McpClientPool(Egress.PublicOnly, allowStdio: false);
        var mcp = SoftwareMcp.Http("https://learn.microsoft.com/api/mcp");

        var transport = pool.CreateTransport("microsoft/learn", mcp, new Dictionary<string, string> { ["Authorization"] = "Bearer tok" });

        Assert.IsType<HttpClientTransport>(transport);
    }

    [Theory]
    [InlineData("")]
    [InlineData("ftp://example.com/mcp")]
    [InlineData("https://user:pass@example.com/mcp")]
    public async Task CreateTransport_RejectsInvalidHttpEndpoints(string url)
    {
        await using var pool = new McpClientPool(Egress.PublicOnly, allowStdio: false);
        var mcp = SoftwareMcp.Http(url);

        Assert.Throws<ArgumentException>(() => pool.CreateTransport("acme/bad", mcp, null));
    }
}
