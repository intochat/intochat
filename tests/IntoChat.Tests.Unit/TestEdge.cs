using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Testing;

namespace IntoChat.Tests;

internal static class TestEdge
{
    public static ICallerAmbient Callers => TestCallerAmbient.Instance;

    public static CallerAuthority Authority { get; } = new(TestCallerAmbient.Instance);

    public static IServiceProvider WithEdge(IServiceProvider inner) => new EdgeServices(inner);

    private sealed class EdgeServices(IServiceProvider inner) : IServiceProvider
    {
        public object? GetService(Type serviceType) => serviceType == typeof(CallerAuthority) ? Authority : inner.GetService(serviceType);
    }
}
