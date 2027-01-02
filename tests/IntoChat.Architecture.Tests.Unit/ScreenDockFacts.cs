using System.Reflection;
using IntoChat.Sdk.UI.Screens;

namespace IntoChat.Architecture.Tests.Unit;

/// <summary>Two screens with one Dock index have no defined order, so each index belongs to one screen.</summary>
public sealed class ScreenDockFacts
{
    // Notes and Browser share 7, Tasks and Gallery share 8. Lower this when one of them moves or goes; never raise it.
    private const int SharedDockCeiling = 2;

    [Fact]
    public void DockIndicesAreUniqueUpToTheCeiling()
    {
        var docked = DockedScreens();
        Assert.True(docked.Length >= 10, $"Expected the docked screens of every package, found {docked.Length}.");

        var shared = Shared(docked);

        Assert.True(
            shared.Length <= SharedDockCeiling,
            $"Screens on a taken Dock index ({shared.Length}) exceeded the ceiling ({SharedDockCeiling}):\n{string.Join('\n', shared)}");
    }

    [Fact]
    public void AThirdPairIsOverTheCeiling()
    {
        var docked = DockedScreens();
        var free = docked.Max(static s => s.Dock) + 1;

        Assert.Equal(Shared(docked).Length + 1, Shared([.. docked, ("one", free), ("two", free)]).Length);
        Assert.True(Shared([("a", 1), ("b", 1), ("c", 2), ("d", 2), ("e", 3), ("f", 3)]).Length > SharedDockCeiling);
        Assert.True(Shared([("a", 1), ("b", 1), ("c", 1), ("d", 1)]).Length > SharedDockCeiling);
        Assert.Empty(Shared([("a", 1), ("b", 2)]));
    }

    private static (string Name, int Dock)[] DockedScreens()
        => [.. ProductionArchitecture.SoftwareTypes
            .Select(static type => (type.FullName!, type.GetCustomAttribute<ScreenAttribute>(inherit: false)?.Dock ?? -1))
            .Where(static screen => screen.Item2 >= 0)];

    private static string[] Shared((string Name, int Dock)[] docked)
        => [.. docked.GroupBy(static s => s.Dock)
            .SelectMany(static g => g.OrderBy(static s => s.Name, StringComparer.Ordinal).Skip(1).Select(s => $"Dock {g.Key}: {s.Name}"))];
}
