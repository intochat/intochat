using DigitalBrain.Capabilities.Http;

namespace DigitalBrain.Testing;

public sealed class HandlerEgress(HttpMessageHandler handler) : IEgress
{
    private readonly List<string> _names = [];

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
