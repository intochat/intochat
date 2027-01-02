using System.Net;
using System.Net.WebSockets;
using ArtCraft.Software.Suite.Internal;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ArtCraft.Software.Suite.Specs;

// WebKit opens a WebSocket over HTTP/2 as an extended CONNECT, so a bridge that only maps GET answers 405
// and the studio window in the macOS app never reaches the kernel.
public sealed class StudioBridgeHttp2Facts
{
    [Fact]
    public async Task StudioBridge_TreatsAWebSocketTheSameOverHttp2AsOverHttp11()
    {
        var overHttp11 = await HandshakeStatusAsync(HttpProtocols.Http1, HttpVersion.Version11);
        var overHttp2 = await HandshakeStatusAsync(HttpProtocols.Http2, HttpVersion.Version20);

        Assert.Equal(HttpStatusCode.Unauthorized, overHttp11);
        Assert.Equal(overHttp11, overHttp2);
    }

    private static async Task<HttpStatusCode> HandshakeStatusAsync(HttpProtocols protocols, Version version)
    {
        var ct = TestContext.Current.CancellationToken;
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, 0, listen => listen.Protocols = protocols));
        builder.Services.AddSingleton<StudioBridgeHub>();
        builder.Services.AddAuthentication();
        builder.Services.AddAuthorization(static auth => auth.AddPolicy("IntoChatOS.Policy", static policy => policy.RequireAssertion(static _ => true)));
        await using var app = builder.Build();
        app.UseWebSockets();
        app.UseAuthorization();
        ArtCraftWebEndpoints.Map(app);
        await app.StartAsync(ct);

        using var socket = new ClientWebSocket();
        socket.Options.HttpVersion = version;
        socket.Options.HttpVersionPolicy = HttpVersionPolicy.RequestVersionExact;
        socket.Options.CollectHttpResponseDetails = true;
        using var http = new HttpMessageInvoker(new SocketsHttpHandler());
        var address = new UriBuilder(app.Urls.Single()) { Scheme = "ws", Path = "/artcraft/figcraft/bridge" }.Uri;
        await Assert.ThrowsAsync<WebSocketException>(() => socket.ConnectAsync(address, http, ct));
        return socket.HttpStatusCode;
    }
}
