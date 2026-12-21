namespace DigitalBrain.Testing.Silo;

public sealed class SiloConformanceFixture : IAsyncDisposable
{
    private readonly List<TestBrainHost> _hosts = [];

    public TestBrainHost CreateHost(string brainId = "silo-conformance", BrainOptions? options = null)
    {
        var host = TestBrainHost.Create(brainId, options);
        _hosts.Add(host);
        return host;
    }

    public async ValueTask DisposeAsync()
    {
        for (var i = _hosts.Count - 1; i >= 0; i--)
        {
            await _hosts[i].DisposeAsync();
        }

        _hosts.Clear();
    }
}
