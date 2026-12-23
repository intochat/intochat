using DigitalBrain.Engine;

namespace IntoChat.OS.Supervisor;

public sealed record OperatingSystemBootOptions(
    string HomeDirectory,
    bool IsPid1BareMetal = false)
{
    public string StateDirectory => Path.Combine(HomeDirectory, "state");
    public string SoftwareDirectory => Path.Combine(HomeDirectory, "software");
    public string CasDirectory => Path.Combine(HomeDirectory, "cas");
}

public sealed class OperatingSystemHost : IAsyncDisposable
{
    private readonly Brain _bus;

    public OperatingSystemHost(OperatingSystemBootOptions options, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        Options = options;
        Directory.CreateDirectory(options.StateDirectory);
        Directory.CreateDirectory(options.SoftwareDirectory);
        Directory.CreateDirectory(options.CasDirectory);
        LockStore = new AtomicSoftwareLockStore(options.StateDirectory, clock);
        _bus = new Brain(new BrainId("os-bus"));
    }

    public OperatingSystemBootOptions Options { get; }

    public AtomicSoftwareLockStore LockStore { get; }

    public IBrain SignalBus => _bus;

    public ValueTask DisposeAsync() => _bus.DisposeAsync();
}
