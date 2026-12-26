using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Testing;

namespace IntoChat.Tests;

internal static class TestEdge
{
    public static ICallerAmbient Callers => TestCallerAmbient.Instance;

    public static CallerAuthority Authority => RingZeroTestHarness.DefaultEdge;
}
