using IntoChat.Access;
using IntoChat.Testing;

namespace IntoChat.Tests;

internal static class TestEdge
{
    private static readonly TestHost Host = TestHost.Local();

    public static CallerAuthority Authority => Host.Edge;

    public static ICallerAmbient Callers => Host.Callers;
}
