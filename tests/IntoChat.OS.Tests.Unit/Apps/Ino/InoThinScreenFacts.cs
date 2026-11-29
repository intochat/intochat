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
/// enforces &lt;= 5 [Slot]s per composed screen/neuron (InoApp: 7, one named exception), zero mutable cached grain fields/properties,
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

    // The one owner-approved exception: InoApp also holds ITasks and ICodeOrchestration, because TasksNeuron.AnswerAsk and
    // CodeOrchestrationSynapse.CrystallizeAsync accept a relayed person only when the call's Via is app.ino itself.
    private static readonly Dictionary<Type, (int Max, string[] Extra)> SlotExceptions = new()
    {
        [typeof(InoApp)] = (7, ["Tasks", "CodeOrchestrations"]),
    };

    [Fact]
    public void EveryInoScreenAndSubScreenHasAtMostFiveSlots()
    {
        var violations = new List<string>();
        foreach (var type in ComposedInoTypes)
        {
            var slots = type
                .GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Where(static p => p.IsDefined(typeof(SlotAttribute), inherit: false))
                .Select(static p => p.Name)
                .ToArray();
            var (max, extra) = SlotExceptions.GetValueOrDefault(type, (5, []));
            if (slots.Length > max || slots.Except(extra, StringComparer.Ordinal).Count() > 5)
            {
                violations.Add($"{type.Name}: {slots.Length} [Slot]s (max allowed: {max}; beyond 5 only {string.Join(", ", extra)})");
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
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton<DigitalBrain.Capabilities.Secrets.ISecretRedactor, NoSecrets>(services);
        Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton(services, TimeProvider.System);
        await using (var os2 = TestOS.Local(options => options.Services = Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(services)))
        {
            os2.RegisterCatalog();
            os2.Register(typeof(IntoChat.OS.Modules.AI.AIModule).Assembly);
            os2.Register(typeof(FlutterModule).Assembly);
            os2.Register(typeof(UiModule).Assembly);
            os2.SeedStoredState(inoId, serializedState);
            using var person = os2.Edge.Enter(os2.Edge.Person("local", "local", brain));

            // The transcript lives only in the conversation: a fresh grain must import it into its (empty) thread child again.
            var conversation = os2.Get<IConversation>(new NeuronId(brain, IConversation.Type, InoModel.ConversationKeyOf("c-reactivate")));
            await conversation.Post("Transcript after reactivation.", "reactivation-post");

            var ino2 = await os2.Install<InoApp>();

            Assert.Equal("c-reactivate", ino2.App.State.ConversationId);
            Assert.True(ino2.App.State.DevUiMode);
            Assert.True(ino2.App.State.SidebarCollapsed);
            Assert.True(ino2.App.State.DrawerOpen);
            Assert.Equal("Reactivation Preview", ino2.App.State.ActiveArtifact?.Title);
            Assert.Null(ino2.App.State.Messages);

            var renderedJson = JsonSerializer.Serialize(ino2.App.Render(), JsonSerializerOptions.Web);
            Assert.Contains("Reactivation Preview", renderedJson, StringComparison.Ordinal);
            Assert.Contains("Transcript after reactivation.", await InoDrawing.ThreadTexts(os2, brain));
        }
    }

    [Fact]
    public async Task ThreadShelfAndHistoryAreRenderOnlyInputsThatAreNeverPersistedOrJournaled()
    {
        var brain = new BrainId("local");
        var inoId = new NeuronId(brain, "app.ino", "default");
        await using var os = TestOS.Local();
        os.RegisterCatalog();
        os.Register(typeof(FlutterModule).Assembly);
        os.Register(typeof(UiModule).Assembly);
        using var person = os.Edge.Enter(os.Edge.Person("local", "local", brain));

        var sessions = os.Get<IThreadDirectory>(new NeuronId(brain, Threads.Type, IThreadDirectory.DefaultKey));
        await sessions.Create("main", "Main chat");
        await sessions.Create("c-shelved", "Shelved Render Input");
        await sessions.Create("c-archived", "Archived Render Input");
        await sessions.Archive("c-archived");

        var ino = await os.Install<InoApp>();
        await ino.Request("toggle-history", new InoToggleHistory());

        // The live render inputs are read from ino.messenger and drawn.
        Assert.Contains(ino.App.State.Shelf?.Entries ?? [], static e => e.Id == "c-shelved");
        Assert.Contains(ino.App.State.ArchivedSessions?.Entries ?? [], static e => e.Id == "c-archived");
        var rendered = JsonSerializer.Serialize(ino.App.Render(), JsonSerializerOptions.Web);
        Assert.Contains("Shelved Render Input", rendered, StringComparison.Ordinal);
        Assert.Contains("Archived Render Input", rendered, StringComparison.Ordinal);

        // The stored state (the serializer the runtime saves with) carries neither list.
        var stored = System.Text.Encoding.UTF8.GetString(RuntimeProtocol.SerializeToUtf8Bytes(ino.App.State, typeof(InoAppState)));
        using (var document = JsonDocument.Parse(stored))
        {
            var names = document.RootElement.EnumerateObject().Select(static p => p.Name).ToArray();
            Assert.DoesNotContain(names, static n => n.Equals(nameof(InoAppState.Shelf), StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(names, static n => n.Equals(nameof(InoAppState.ArchivedSessions), StringComparison.OrdinalIgnoreCase));
        }
        Assert.DoesNotContain("Shelved Render Input", stored, StringComparison.Ordinal);
        Assert.DoesNotContain("Archived Render Input", stored, StringComparison.Ordinal);

        // Nothing Ino journaled carries them either.
        var journaled = os.Journal(brain).Signals(inoId)
            .Select(static j => JsonSerializer.Serialize(j.Signal, j.Signal.GetType(), RuntimeProtocol.OptionsFor(j.Signal.GetType())))
            .ToArray();
        Assert.NotEmpty(journaled);
        Assert.All(journaled, static json =>
        {
            Assert.DoesNotContain("Shelved Render Input", json, StringComparison.Ordinal);
            Assert.DoesNotContain("Archived Render Input", json, StringComparison.Ordinal);
        });
    }

    private sealed class NoSecrets : DigitalBrain.Capabilities.Secrets.ISecretRedactor
    {
        public ValueTask<string?> Redact(string? text, CancellationToken cancellationToken) => ValueTask.FromResult(text);
        public ValueTask<int> TailLength(CancellationToken cancellationToken) => ValueTask.FromResult(0);
    }

    private static bool IsInitOnly(MethodInfo setter)
        => setter.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit));
}
