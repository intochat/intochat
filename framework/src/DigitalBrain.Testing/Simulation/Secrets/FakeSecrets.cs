using System.Collections.Concurrent;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Testing.Conformance;
using DigitalBrain.Testing.Conformance.Identity;
using DigitalBrain.Testing.Conformance.Secrets;

namespace DigitalBrain.Testing;

public sealed class FakeSecrets(AmbientCallerScope? callers = null) : InMemorySecrets(callers)
{
    private readonly ConcurrentQueue<string> _calls = new();

    public IReadOnlyList<string> Calls => [.. _calls];

    protected override void OnCall(string member) => _calls.Enqueue(member);
}

public sealed class FakeIdentity(AmbientCallerScope? callers = null, TimeProvider? time = null) : InMemoryIdentity(callers, time)
{
    private readonly ConcurrentQueue<string> _calls = new();

    public IReadOnlyList<string> Calls => [.. _calls];

    protected override void OnCall(string member) => _calls.Enqueue(member);
}

public static class TestOSSecretsIdentityExtensions
{
    public static TestOS WithSecrets(this TestOS os, string name, ISecrets secrets)
    {
        ArgumentNullException.ThrowIfNull(os);
        return os.With(name, secrets);
    }

    public static TestOS WithSecrets(this TestOS os, string name, Action<FakeSecrets> configure)
    {
        ArgumentNullException.ThrowIfNull(os);
        var fake = new FakeSecrets();
        ArgumentNullException.ThrowIfNull(configure);
        configure(fake);
        return os.With<ISecrets>(name, fake);
    }

    public static TestOS WithSecrets(this TestOS os, string name) => os.WithSecrets(name, static _ => { });

    public static TestOS WithIdentity(this TestOS os, string name, IIdentity identity, IGrants grants)
    {
        ArgumentNullException.ThrowIfNull(os);
        return os.With(name, identity).With(name, grants);
    }

    public static TestOS WithIdentity(this TestOS os, string name, Action<FakeIdentity> configure)
    {
        ArgumentNullException.ThrowIfNull(os);
        var fake = new FakeIdentity(time: os.Clock);
        ArgumentNullException.ThrowIfNull(configure);
        configure(fake);
        return os.WithIdentity(name, fake, fake).With<ISessions>(name, fake).With<IIdentityProvider>(name, fake);
    }

    public static TestOS WithIdentity(this TestOS os, string name) => os.WithIdentity(name, static _ => { });
}
