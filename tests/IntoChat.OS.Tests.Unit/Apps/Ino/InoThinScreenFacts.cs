using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Invocation;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Apps.Ino;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.UI;
using IntoChat.OS.Tests;
using IntoChat.OS.Tests.Unit;

namespace IntoChat.OS.Apps.Tests.Unit.Ino;

/// <summary>
/// Structural and lifecycle invariants for Item #642 Wave 1B thin-screen slimming of <see cref="InoApp"/>:
/// enforces &lt;= 5 [Slot]s per composed screen/neuron, zero mutable cached grain fields/properties,
/// and lossless grain deactivation/reactivation round-trips.
/// </summary>
public sealed class InoThinScreenFacts
{
    private static readonly Type[] ComposedInoTypes =
    [
        typeof(InoApp),
        typeof(InoMessengerStore),
        typeof(InoModelRuntime),
        typeof(InoSpecialistsSquads),
        typeof(InoPrPreviewDrawer),
        typeof(InoWorkspaceTools),
    ];

    [Fact]
    public void EveryInoScreenAndSubScreenHasAtMostFiveSlots()
    {
        var violations = new List<string>();
        foreach (var type in ComposedInoTypes)
        {
            var slotCount = type
                .GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Count(static p => p.IsDefined(typeof(SlotAttribute), inherit: false));

            if (slotCount > 5)
            {
                violations.Add($"{type.Name}: {slotCount} [Slot]s (max allowed: 5)");
            }
        }

        Assert.True(violations.Count == 0, "Composed Ino screen/neuron exceeded 5 [Slot] limit:\n" + string.Join('\n', violations));
    }

    [Fact]
    public void EveryInoScreenAndSubScreenHasZeroMutableInstanceFieldsOrProperties()
    {
        var violations = new List<string>();
        foreach (var type in ComposedInoTypes)
        {
            var mutableProps = type
                .GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Where(static p => p.SetMethod is not null && !IsInitOnly(p.SetMethod))
                .Select(p => $"{type.Name}.{p.Name} (mutable setter)")
                .ToArray();
            violations.AddRange(mutableProps);

            var mutableFields = type
                .GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Where(static f => !f.IsInitOnly)
                .Select(f => $"{type.Name}.{f.Name} (non-readonly field)")
                .ToArray();
            violations.AddRange(mutableFields);
        }

        Assert.True(
            violations.Count == 0,
            "Mutable grain instance fields/properties are forbidden on InoApp and its composed sub-screens:\n"
            + string.Join('\n', violations));
    }

    [Fact]
    public async Task InoAppSurvivesDeactivationAndReactivationWithoutStateLossOrStaleCache()
    {
        var brain = new BrainId("local");
        var inoId = new NeuronId(brain, "app.ino", "default");
        string serializedState;

        // Phase 1: Activate InoApp, mutate UI + shelf + drawer state, and capture persisted state.
        await using (var os1 = TestOS.Local())
        {
            os1.RegisterCatalog();
            os1.Register(typeof(FlutterModule).Assembly);
            os1.Register(typeof(UiModule).Assembly);
            using var person = os1.Edge.Enter(os1.Edge.Person("local", "local", brain));

            var sessions = os1.Get<IThreadDirectory>(new NeuronId(brain, Threads.Type, IThreadDirectory.DefaultKey));
            await sessions.Create("main", "Main chat");
            await sessions.Create("c-reactivate", "Reactivation Thread");

            var ino1 = await os1.Install<InoApp>();
            await ino1.Request("switch-conversation", new InoSwitchConversation("c-reactivate"));
            await ino1.Request("toggle-devui", new InoToggleDevUi());
            await ino1.Request("toggle-sidebar", new InoToggleSidebar());
            await ino1.Request("open-drawer", new InoOpenDrawer(
                ArtifactId: "artifact-reactivate",
                Title: "Reactivation Preview",
                Kind: "artifact"));

            Assert.Equal("c-reactivate", ino1.App.State.ConversationId);
            Assert.True(ino1.App.State.DevUiMode);
            Assert.True(ino1.App.State.SidebarCollapsed);
            Assert.True(ino1.App.State.DrawerOpen);
            Assert.Equal("Reactivation Preview", ino1.App.State.ActiveArtifact?.Title);
            Assert.Null(ino1.App.State.Messages);

            serializedState = JsonSerializer.Serialize(ino1.App.State, RuntimeProtocol.OptionsFor(typeof(InoAppState)));
        }

        // Phase 2: Fresh TestOS + fresh InoApp grain instance seeded ONLY from persisted state (simulating Orleans deactivation/reactivation).
        await using (var os2 = TestOS.Local())
        {
            os2.RegisterCatalog();
            os2.Register(typeof(FlutterModule).Assembly);
            os2.Register(typeof(UiModule).Assembly);
            os2.SeedStoredState(inoId, serializedState);
            using var person = os2.Edge.Enter(os2.Edge.Person("local", "local", brain));

            var ino2 = await os2.Install<InoApp>();

            Assert.Equal("c-reactivate", ino2.App.State.ConversationId);
            Assert.True(ino2.App.State.DevUiMode);
            Assert.True(ino2.App.State.SidebarCollapsed);
            Assert.True(ino2.App.State.DrawerOpen);
            Assert.Equal("Reactivation Preview", ino2.App.State.ActiveArtifact?.Title);
            Assert.Null(ino2.App.State.Messages);

            var renderedJson = JsonSerializer.Serialize(ino2.App.Render(), JsonSerializerOptions.Web);
            Assert.Contains("Reactivation Preview", renderedJson, StringComparison.Ordinal);
        }
    }

    private static bool IsInitOnly(MethodInfo setter)
        => setter.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit));
}
