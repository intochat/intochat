using IntoChat.Access;
using IntoChat.Testing;

namespace IntoChat.Tests;

internal static class TestEdge
{
    public static ICallerAmbient Callers => TestCallerAmbient.Instance;

    public static CallerAuthority Authority => RingZeroTestHarness.DefaultEdge;
}
