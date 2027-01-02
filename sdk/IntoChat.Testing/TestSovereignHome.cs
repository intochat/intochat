using IntoChat.Host.Configuration;
using IntoChat.Sdk.Sandbox.Hosting;

namespace IntoChat.Testing;

/// <summary>Homes for tests. They read nothing from the environment, so a test never sees the home of the person who runs it.</summary>
public static class TestSovereignHome
{
    public static SovereignHome Amnesic { get; } = At(SovereignHome.AmnesicToken);

    public static SovereignHome At(string requested)
        => SovereignHome.Resolve(
            key => key == IntoChatOSNames.HomeKey ? requested : null,
            static _ => false,
            static _ => null);

    /// <summary>A home in a new folder name under the temporary folder. Nothing is created until something writes there.</summary>
    public static SovereignHome Temporary()
        => At(Path.Combine(Path.GetTempPath(), "intochat-test-home-" + Guid.NewGuid().ToString("N")));
}
