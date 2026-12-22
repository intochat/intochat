namespace DigitalBrain.Hosting;

public interface IInProcessHostFactory
{
    Task<IInProcessHost> Start(InProcessHostOptions options, CancellationToken ct);
}

public interface IInProcessHost : IAsyncDisposable
{
    IServiceProvider Services { get; }

    string Home { get; }

    Task Restart(CancellationToken ct);
}
