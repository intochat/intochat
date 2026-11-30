namespace DigitalBrain.Capabilities.Http;

// The one source of outbound HTTP clients. A client exists only for a name declared with a policy (Egress.AddEgressClient), so
// no request leaves the process without one. A client is also the invoker a websocket dials through
// (ClientWebSocket.ConnectAsync(uri, invoker, ct)), so the socket is vetted by the same connect.
public interface IEgress
{
    // The client of a declared name; an undeclared name is refused with InvalidOperationException.
    HttpClient Client(string name);
}
