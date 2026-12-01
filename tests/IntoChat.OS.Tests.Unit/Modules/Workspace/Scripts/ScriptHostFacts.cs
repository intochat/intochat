using System.Collections.Immutable;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.Apps.Scripts;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Serialization;
using Orleans.Storage;

namespace IntoChat.OS.Tests.Unit.Modules.Workspace.Scripts;

public sealed class ScriptHostFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void SavedScript_RoundTrips_ThroughSourceGeneratedJsonContext()
    {
        var saved = new SavedScript(
            Name: "poems",
            Title: "Poem Writer",
            Summary: "Writes poems for tasks.",
            Source: "Console.WriteLine(\"hello\");");

        var json = JsonSerializer.Serialize(saved, ScriptHostJsonContext.Default.SavedScript);
        var roundTripped = JsonSerializer.Deserialize(json, ScriptHostJsonContext.Default.SavedScript);

        Assert.NotNull(roundTripped);
        Assert.Equal(saved, roundTripped);
    }

    [Fact]
    public async Task ScriptHostNeuron_ListsEmptyArchive_WhenNoScriptsStored()
    {
        var brain = new BrainId("local");
        await using var os = TestOS.Local().Register<ScriptHostNeuron>();
        using var _ = os.Edge.Enter(os.Edge.Person("local", "local", brain));

        var host = os.Get<IScriptHost>(new NeuronId(brain, "workspace.scripts", IScriptHost.DefaultKey));
        var saved = os.Get<ISavedScripts>(new NeuronId(brain, "workspace.scripts", IScriptHost.DefaultKey));

        Assert.Empty(await host.ListAsync(Ct));
        Assert.Empty(await saved.ListAsync(Ct));
    }

    [Fact]
    public async Task ScriptHostNeuron_FoldsLegacyId0DictionaryIntoId1Array_WithoutLosingSource()
    {
        var brain = new BrainId("local");
        var neuronId = new NeuronId(brain, "workspace.scripts", IScriptHost.DefaultKey);
        var legacyRecord = new HostedScriptRecord(
            Name: "scrum-master",
            Title: "Scrum Master",
            Summary: "Syncs Linear into RelateDB.",
            EntryScript: "scrum-master.cs",
            Version: "1.0.0",
            AllowedContracts: ["linear", "relate.graph"],
            SubscribedSignals: ["linear.issue-changed"],
            ScriptSource: "// preserved user source\nConsole.WriteLine(\"hi\");",
            Status: 1);

        var legacyState = new ScriptHostState(
            Scripts: ImmutableDictionary<string, HostedScriptRecord>.Empty
                .WithComparers(StringComparer.Ordinal)
                .Add("scrum-master", legacyRecord),
            Records: null);

        // Verify Orleans serializer round-trips legacy state cleanly.
        using var serializerProvider = new ServiceCollection().AddSerializer().BuildServiceProvider();
        IGrainStorageSerializer storage = new OrleansGrainStorageSerializer(serializerProvider.GetRequiredService<Serializer>());
        var roundTrippedState = storage.Deserialize<ScriptHostState>(storage.Serialize(legacyState));
        Assert.NotNull(roundTrippedState?.Scripts);
        Assert.Single(roundTrippedState!.Scripts!);

        await using var os = TestOS.Local().Register<ScriptHostNeuron>();
        var jsonOptions = DigitalBrain.Invocation.RuntimeProtocol.OptionsFor(typeof(ScriptHostState));
        os.SeedStoredState(neuronId, JsonSerializer.Serialize(legacyState, jsonOptions));
        using var _ = os.Edge.Enter(os.Edge.Person("local", "local", brain));

        var host = os.Get<ISavedScripts>(neuronId);
        var listed = await host.ListAsync(Ct);

        var item = Assert.Single(listed);
        Assert.Equal("scrum-master", item.Name);
        Assert.Equal("Scrum Master", item.Title);
        Assert.Equal("Syncs Linear into RelateDB.", item.Summary);
        Assert.Equal("// preserved user source\nConsole.WriteLine(\"hi\");", item.Source);

        var storedJson = await ((DigitalBrain.Kernel.IBrainObserver)os).State(neuronId, Ct);
        Assert.NotNull(storedJson);
        var persisted = JsonSerializer.Deserialize<ScriptHostState>(storedJson.Value.GetRawText(), jsonOptions);
        Assert.Null(persisted?.Scripts);
        Assert.NotNull(persisted?.Records);
        Assert.Single(persisted!.Records!);
        Assert.Equal(legacyRecord.ScriptSource, persisted.Records![0].ScriptSource);
    }
}
