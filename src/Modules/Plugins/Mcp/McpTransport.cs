using DigitalBrain.Capabilities.Http;

namespace IntoChat.OS.Modules.Mcp;

// The one handler every MCP session sends through. A person names the MCP server, so the kernel's own request must not reach
// its network: the handler never follows a redirect, never goes through a proxy, and vets every connection at connect time
// (VettedConnect), which also defeats DNS rebinding. Loopback only when the kernel runs on the person's own machine.
internal sealed class McpTransport(HttpMessageHandler handler)
{
    // For a session built without the module's registration: fails toward a hosted kernel, so loopback is refused.
    public static McpTransport NoLoopback { get; } = Vetted(allowLoopback: false);

    public HttpMessageHandler Handler { get; } = handler ?? throw new ArgumentNullException(nameof(handler));

    public static McpTransport Vetted(bool allowLoopback, VettedConnect.Resolver? resolve = null)
        => new(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            ConnectCallback = new VettedConnect(resolve ?? VettedConnect.Dns, allowLoopback).Connect,
        });
}
