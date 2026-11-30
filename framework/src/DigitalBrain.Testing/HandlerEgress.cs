using DigitalBrain.Capabilities.Http;

namespace DigitalBrain.Testing;

// An egress whose every client sends through one given handler (a stub server, a recording handler), so a fact can stand in
// for the network without a module building its own client. The handler is the test's to dispose.
public sealed class HandlerEgress(HttpMessageHandler handler) : IEgress
{
    private readonly List<string> _names = [];

    // The names clients were asked for, in order.
    public IReadOnlyList<string> Names
    {
        get
        {
            lock (_names)
            {
                return [.. _names];
            }
        }
    }

    public HttpClient Client(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        lock (_names)
        {
            _names.Add(name);
        }

        return new(handler, disposeHandler: false);
    }
}
