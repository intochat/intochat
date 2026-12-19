using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Json;
using DigitalBrain.Invocation;
using DigitalBrain.Runtime.Synapses;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using DigitalBrain.Units;
using Microsoft.Extensions.Logging.Abstractions;

namespace DigitalBrain.Testing.Tests.Unit.Synapses;

[Collection(DigitalBrain.Testing.Tests.Unit.Host.AlcUnloadCollection.Name)]
public sealed class AlcCollectibleUnloadFacts
{
    private const string BudgetSource = """
        namespace Me.TestAlc;

        [Signal("alc.charging")]
        public sealed record Charging(decimal Amount) : Signal;

        [State("alc.week")]
        public sealed record WeekSpend(decimal Spent = 0)
        {
            public WeekSpend() : this(0) { }
        }

        public static class Budget
        {
            [Synapse(typeof(Charging), "alc.week")]
            public static WeekSpend WeeklyCap(Charging s, WeekSpend t) =>
                t with { Spent = t.Spent + s.Amount };
        }
        """;

    private static SynapseBuild CompileSource(string key = "Me.TestAlc")
    {
        var source = new SynapseSource(key, new Dictionary<string, string> { ["Budget.cs"] = BudgetSource }, null);
        var compiler = new SynapseCompiler(ReferenceSet.FromDefaultContext());
        var build = compiler.Compile(source);
        if (!build.Success)
        {
            throw new InvalidOperationException($"Compilation failed: {string.Join("\n", build.Diagnostics)}");
        }
        return build;
    }

    [Fact]
    public async Task InspectStateUsingOptionsFor_AllowsCollectibleAlcToUnloadCleanly()
    {
        var loader = new UnitLoader();
        var build = CompileSource("Me.TestAlcClean");

        var (weakAlc, inspectedJson) = RunInspectAndTriggerUnload(loader, build);

        Assert.NotNull(inspectedJson);
        Assert.Equal(42m, inspectedJson.Value.GetProperty("spent").GetDecimal());

        await DigitalBrain.Testing.AsyncWait.EventuallyAsync(() =>
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            return IsDead(weakAlc);
        }, ct: TestContext.Current.CancellationToken);
        Assert.True(IsDead(weakAlc), "The collectible ALC must unload cleanly after IStateInspectable.InspectState was invoked.");
    }

    [Fact]
    public async Task SerializingThroughRuntimeProtocolJson_PinsCollectibleAlc_PreventingCleanUnload()
    {
        var loader = new UnitLoader();
        var build = CompileSource("Me.TestAlcPin");

        var weakAlc = RunPoisonousSerializeAndTriggerUnload(loader, build);

        for (var i = 0; i < 5; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            await Task.Yield();
        }

        Assert.False(IsDead(weakAlc), "WeakReference to AssemblyLoadContext must still be alive (pinned).");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool IsDead(WeakReference<AssemblyLoadContext> weak) => !weak.TryGetTarget(out _);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference<AssemblyLoadContext> WeakAlc, JsonElement? InspectedJson) RunInspectAndTriggerUnload(UnitLoader loader, SynapseBuild build)
    {
        var image = new BuildImage(new BuildRef("Me.TestAlcClean", build.Hash), build.AssemblyName, build.Assembly, build.Symbols, build.ContractAbiHash);
        var handle = loader.Acquire(image);
        var element = AttachPrimeAndInspect(loader, handle);
        var weakAlc = GetWeak(handle);
        handle.Dispose();
        return (weakAlc, element);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static JsonElement? AttachPrimeAndInspect(UnitLoader loader, UnitHandle handle)
    {
        var stateType = handle.Catalog.States["alc.week"];
        var neuron = (Neuron)Activator.CreateInstance(typeof(UnitNeuron<>).MakeGenericType(stateType), new SynapseCatalogSource(SynapseCatalog.Scan(), loader), NullLoggerFactory.Instance)!;
        var context = new FakeNeuronContext(new NeuronId(new BrainId("alice"), "alc.week", "default"));
        NeuronAttachment.Attach(neuron, context);
        var storedUnit = Activator.CreateInstance(typeof(StoredUnit<>).MakeGenericType(stateType), Activator.CreateInstance(stateType, 42m)!, null)!;
        context.MemoryState.Save(storedUnit, []).GetAwaiter().GetResult();
        NeuronAttachment.Activate(neuron, CancellationToken.None).GetAwaiter().GetResult();
        var element = ((IStateInspectable)neuron).InspectState(CancellationToken.None).GetAwaiter().GetResult();
        NeuronAttachment.Deactivate(neuron, DeactivationCause.Shutdown, CancellationToken.None).GetAwaiter().GetResult();
        context.MemoryState.Clear().GetAwaiter().GetResult();
        return element;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<AssemblyLoadContext> GetWeak(UnitHandle handle)
        => new(AssemblyLoadContext.GetLoadContext(handle.Catalog.States["alc.week"].Assembly)!);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<AssemblyLoadContext> RunPoisonousSerializeAndTriggerUnload(UnitLoader loader, SynapseBuild build)
    {
        var image = new BuildImage(new BuildRef("Me.TestAlcPin", build.Hash), build.AssemblyName, build.Assembly, build.Symbols, build.ContractAbiHash);
        var handle = loader.Acquire(image);
        var weakAlc = GetWeak(handle);

        var stateType = handle.Catalog.States["alc.week"];
        var initialCustomState = Activator.CreateInstance(stateType, 99m)!;

        _ = JsonSerializer.SerializeToElement(initialCustomState, stateType, RuntimeProtocol.Json);

        handle.Dispose();
        return weakAlc;
    }
}
