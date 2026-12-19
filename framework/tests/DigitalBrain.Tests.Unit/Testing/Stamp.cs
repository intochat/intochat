using DigitalBrain.Access;

namespace DigitalBrain.Testing.Tests.Unit;

internal static class TestStamp
{
    private static readonly EdgeAuthority Edge = new(TestCallerAmbient.Instance);

    public static IDisposable Kernel() => Edge.EnterKernel(BrainId.Kernel);

    public static IDisposable Person(string brain, string principal = "ada")
        => Edge.Enter(Edge.Person(principal, principal + "-account", new BrainId(brain)));

    public static IDisposable App(string brain, string key, string principal = "ada")
        => Edge.Enter(Edge.App(key, new Actor.Person(principal, principal + "-account"), new BrainId(brain)));
}
