namespace DigitalBrain.Testing;

public sealed class JourneyEnvironment
{
    private readonly Action<FakeSet> _configure;

    private JourneyEnvironment(string name, Action<FakeSet> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);
        Name = name;
        _configure = configure;
    }

    public string Name { get; }

    public static JourneyEnvironment Local() => new("local", static _ => { });

    public static JourneyEnvironment Test(string name, Action<FakeSet> configure) => new(name, configure);

    internal void Configure(FakeSet fakes)
    {
        ArgumentNullException.ThrowIfNull(fakes);
        _configure(fakes);
    }
}
