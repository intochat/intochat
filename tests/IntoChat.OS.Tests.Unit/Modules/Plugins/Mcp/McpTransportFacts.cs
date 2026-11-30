using System.Net;
using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Host.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Mcp.Tests.Unit;

// An MCP server URL is typed by a person, so the kernel's MCP session must never reach the kernel's own network: no redirect
// followed, no proxy, and every connection vetted at connect time, whatever the host name resolves to.
public sealed class McpTransportFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("169.254.169.254")]
    [InlineData("10.0.0.5")]
    [InlineData("127.0.0.1")]
    [InlineData("::ffff:10.0.0.5")]
    [InlineData("fd00::1")]
    public async Task AHostNameThatResolvesInwardIsRefusedAtConnectTime(string address)
    {
        var resolved = IPAddress.Parse(address);
        var transport = McpTransport.Vetted(allowLoopback: false, (_, _) => Task.FromResult(new[] { resolved }));
        await using var session = new McpClientSession(transport);

        var error = await Assert.ThrowsAnyAsync<Exception>(() => session.CreateClientAsync(new Uri("https://mcp.example.test/mcp"), null, Ct));

        Assert.True(IsRefusal(error), $"Expected a connect-time refusal, got {error}");
    }

    [Fact]
    public async Task TheSessionNeverFallsBackToTheSdkDefaultHandler()
    {
        // No transport given: the session still refuses an inward address instead of using the SDK's own client.
        await using var session = new McpClientSession();

        var error = await Assert.ThrowsAnyAsync<Exception>(() => session.CreateClientAsync(new Uri("http://127.0.0.1:9/mcp"), null, Ct));

        Assert.True(IsRefusal(error), $"Expected a connect-time refusal, got {error}");
    }

    [Theory]
    [InlineData(IntoChatOSNames.TopologyCloud, false)]
    [InlineData(IntoChatOSNames.TopologyLocal, true)]
    public async Task TheRegisteredTransportFollowsNoRedirectAndAllowsLoopbackOnlyLocally(string topology, bool loopbackAllowed)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [IntoChatOSNames.TopologyKey] = topology })
            .Build();
        var services = new ServiceCollection();
        McpModule.ConfigureServices(services, configuration);
        await using var provider = services.BuildServiceProvider();

        var sockets = Assert.IsType<SocketsHttpHandler>(provider.GetRequiredService<McpTransport>().Handler);
        Assert.False(sockets.AllowAutoRedirect);
        Assert.False(sockets.UseProxy);
        Assert.NotNull(sockets.ConnectCallback);

        // Port 9 (discard) is closed: a local kernel gets as far as a refused socket, a hosted one is refused before any socket.
        using var client = new HttpClient(sockets, disposeHandler: false);
        var error = await Assert.ThrowsAnyAsync<Exception>(() => client.GetAsync(new Uri("http://127.0.0.1:9/mcp"), Ct));
        Assert.Equal(!loopbackAllowed, IsRefusal(error));
    }

    private static bool IsRefusal(Exception error)
    {
        for (Exception? current = error; current is not null; current = current.InnerException)
        {
            if (current is HostNotAllowedException)
            {
                return true;
            }

            if (current is AggregateException aggregate && aggregate.InnerExceptions.Any(IsRefusal))
            {
                return true;
            }
        }

        return false;
    }
}
