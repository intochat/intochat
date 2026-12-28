using IntoChat.Sdk.Connectors.Http;
using IntoChat.Provisioning.Mcp;
using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Tools;
using ModelContextProtocol.Client;
using Xunit;

namespace IntoChat.Tests.Unit.Provisioning;

public sealed class McpClientPoolVaultEgressTests
{
    [Fact]
    public void ValidateHttpEndpoint_RejectsPlainHttpWhenLoopbackDisallowed()
    {
        var ex = Assert.Throws<InvalidOperationException>(
            () => McpTransportSecurity.ValidateHttpEndpoint("http://api.example.com/mcp"));
        Assert.Contains("HTTPS", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ValidateHttpEndpoint_EnforcesAllowedEgressSniHosts()
    {
        var allowed = new[] { "api.example.com", "*.trusted.dev" };
        var ok1 = McpTransportSecurity.ValidateHttpEndpoint("https://api.example.com/mcp", allowed);
        var ok2 = McpTransportSecurity.ValidateHttpEndpoint("https://sub.trusted.dev/mcp", allowed);

        Assert.Equal("api.example.com", ok1.Host);
        Assert.Equal("sub.trusted.dev", ok2.Host);
        Assert.Throws<InvalidOperationException>(
            () => McpTransportSecurity.ValidateHttpEndpoint("https://evil.example.org/mcp", allowed));
    }

    [Fact]
    public async Task ResolveAuthHeadersAsync_ResolvesVaultAndBearerVaultReferences()
    {
        static ValueTask<string?> Resolver(string key, CancellationToken _) => ValueTask.FromResult<string?>(key switch
        {
            "mcp/api-key" => "secret-123",
            "mcp/token" => "tok-456",
            _ => null,
        });

        var headers = new Dictionary<string, string>
        {
            ["X-Api-Key"] = "vault:mcp/api-key",
            ["Authorization"] = "Bearer vault:mcp/token",
            ["X-Plain"] = "plain-value",
        };

        var resolved = await McpTransportSecurity.ResolveAuthHeadersAsync(headers, Resolver, TestContext.Current.CancellationToken);

        Assert.NotNull(resolved);
        Assert.Equal("secret-123", resolved["X-Api-Key"]);
        Assert.Equal("Bearer tok-456", resolved["Authorization"]);
        Assert.Equal("plain-value", resolved["X-Plain"]);
    }

    [Fact]
    public async Task ResolveAuthHeadersAsync_ThrowsWhenResolverMissingOrSecretNotFound()
    {
        var headers = new Dictionary<string, string> { ["Authorization"] = "Bearer vault:missing/key" };

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => McpTransportSecurity.ResolveAuthHeadersAsync(headers, vaultResolver: null, TestContext.Current.CancellationToken).AsTask());

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => McpTransportSecurity.ResolveAuthHeadersAsync(headers, (_, _) => ValueTask.FromResult<string?>(null), TestContext.Current.CancellationToken).AsTask());
    }

    [Fact]
    public async Task CreateTransportAsync_EnforcesSniAllowlistAndResolvesVaultHeaders()
    {
        await using var pool = new McpClientPool(
            new FakeEgress(),
            allowStdio: false,
            vaultSecretResolver: (key, _) => ValueTask.FromResult<string?>(key == "drive/tok" ? "resolved-tok" : null));

        var mcp = SoftwareMcp.Http("https://mcp.allowed.dev/sse");
        var transport = await pool.CreateTransportAsync(
            "test/mcp",
            mcp,
            new Dictionary<string, string> { ["Authorization"] = "Bearer vault:drive/tok" },
            allowedEgressSniHosts: ["mcp.allowed.dev"],
            ct: TestContext.Current.CancellationToken);

        Assert.IsType<HttpClientTransport>(transport);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => pool.CreateTransportAsync(
                "test/mcp",
                mcp,
                authHeaders: null,
                allowedEgressSniHosts: ["other.allowed.dev"],
                ct: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ListToolsAsync_SkipsUnconfiguredHttpVaultMcpWithoutCallingEgress()
    {
        var egress = new CountingEgress();
        var descriptor = new SoftwareDescriptor(new SoftwareId("github", "github"), "1.0.0")
        {
            Mcp = SoftwareMcp.Http(
                "https://api.githubcopilot.com/mcp/",
                new Dictionary<string, string> { ["GITHUB_TOKEN"] = "vault:github/token" }),
            AllowedEgressSniHosts = ["api.githubcopilot.com"],
        };

        await using var pool = new McpClientPool(
            egress,
            allowStdio: true,
            compiledDescriptors: [descriptor],
            vaultSecretResolver: (_, _) => ValueTask.FromResult<string?>(null));

        var tools = await pool.ListToolsAsync(descriptor.Id, ct: TestContext.Current.CancellationToken);

        Assert.Empty(tools);
        Assert.Equal(0, egress.ClientCalls);
    }

    [Fact]
    public async Task ListToolsAsync_SkipsMissingStdioExecutableCleanly()
    {
        var descriptor = new SoftwareDescriptor(new SoftwareId("zaneris", "passenger"), "1.0.0")
        {
            Mcp = SoftwareMcp.Stdio("definitely_nonexistent_mcp_binary_xyz_12345", ["--mcp"]),
        };

        await using var pool = new McpClientPool(
            new FakeEgress(),
            allowStdio: true,
            compiledDescriptors: [descriptor]);

        var tools = await pool.ListToolsAsync(descriptor.Id, ct: TestContext.Current.CancellationToken);

        Assert.Empty(tools);
    }

    private sealed class CountingEgress : IEgress
    {
        public int ClientCalls { get; private set; }
        public HttpClient Client(string name)
        {
            ClientCalls++;
            return new HttpClient();
        }
    }

    private sealed class FakeEgress : IEgress
    {
        public HttpClient Client(string name) => new();
    }
}
