using DigitalBrain;
using DigitalBrain.Brains;
using DigitalBrain.Contracts;
using DigitalBrain.Kernel;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.State;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Kernel.Composition.Kernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using CompositionKernel = IntoChat.OS.Kernel.Composition.Kernel.OsKernel;
using IntoChatOSNames = IntoChat.OS.Host.Configuration.IntoChatOSNames;

namespace IntoChat.OS.Kernel.Composition;

[Alias("kernel.instance-directory")]
internal interface IInstanceDirectory : IGrainWithStringKey
{
    Task Register(string key, string? creator);
    Task Retire(string key);
    Task<BrainInstance[]> List();
}

[Alias("kernel.instance-types")]
internal interface IInstanceTypes : IGrainWithStringKey
{
    Task Add(string type);
    Task<string[]> List();
}

[Alias("kernel.compiled-types")]
internal interface ICompiledTypeTable : IGrainWithStringKey
{
    Task<BrainType[]> List();
}

[GrainType("kernel.instances")]
internal sealed class InstanceDirectoryGrain(
    [PersistentState("instances", IntoChatOSNames.ClusterGrainStorage)] IPersistentState<InstanceDirectoryGrain.State> store,
    IOptions<InstanceDirectoryOptions> options,
    TimeProvider time) : Grain, IInstanceDirectory
{
    [GenerateSerializer, Alias("kernel.instances.state")]
    [ExportableState]
    public sealed class State
    {
        [Id(0)] public BrainInstance[] Entries { get; set; } = [];
    }

    private string Brain => BrainKey.BrainOf(this.GetPrimaryKeyString());
    private string Type => this.GetPrimaryKeyString()[(Brain.Length + 1)..];

    public async Task Register(string key, string? creator)
    {
        if (!BrainKey.BelongsTo(key, Brain)) { throw new ArgumentException($"'{key}' is not in brain '{Brain}'.", nameof(key)); }
        if (store.State.Entries.Any(entry => entry.Key == key)) { return; }
        var first = store.State.Entries.Length == 0;
        var entries = new List<BrainInstance>(store.State.Entries) { new(Type, key, time.GetUtcNow(), creator) };
        if (entries.Count > options.Value.Limit)
        {
            var over = entries.Count - options.Value.Limit;
            entries = entries.OrderBy(entry => entry.Created).Skip(over).ToList();
        }
        store.State.Entries = [.. entries];
        await store.WriteStateAsync();
        if (first) { await GrainFactory.GetGrain<IInstanceTypes>(Brain).Add(Type); }
    }

    public async Task Retire(string key)
    {
        if (!store.State.Entries.Any(entry => entry.Key == key)) { return; }
        store.State.Entries = [.. store.State.Entries.Where(entry => entry.Key != key)];
        await store.WriteStateAsync();
    }

    public Task<BrainInstance[]> List() => Task.FromResult(store.State.Entries);
}

[GrainType("kernel.types")]
internal sealed class InstanceTypesGrain(
    [PersistentState("types", IntoChatOSNames.ClusterGrainStorage)] IPersistentState<InstanceTypesGrain.State> store) : Grain, IInstanceTypes
{
    [GenerateSerializer, Alias("kernel.types.state")]
    [ExportableState]
    public sealed class State
    {
        [Id(0)] public string[] Types { get; set; } = [];
    }

    public async Task Add(string type)
    {
        if (store.State.Types.Contains(type, StringComparer.Ordinal)) { return; }
        store.State.Types = [.. store.State.Types, type];
        await store.WriteStateAsync();
    }

    public Task<string[]> List() => Task.FromResult(store.State.Types);
}

[GrainType("kernel.compiledtypes")]
internal sealed class CompiledTypeTableGrain(CompiledTypes compiled) : Grain, ICompiledTypeTable
{
    public Task<BrainType[]> List() => Task.FromResult(compiled.Addressed(contract => CompositionKernel.StillGrainType(GrainFactory, contract)));
}

[Alias("kernel.type-table")]
internal interface ITypeTable : IGrainWithStringKey
{
    Task<BrainType[]> List();
    Task<Feature[]> Features();
    Task Load(Feature feature, BrainType[] types);
    Task Unload(string name);
}

[GrainType("kernel.typetable")]
internal sealed class TypeTableGrain(
    CompiledTypes compiled,
    [PersistentState("features", IntoChatOSNames.ClusterGrainStorage)] IPersistentState<TypeTableGrain.State> store) : Grain, ITypeTable
{
    [GenerateSerializer, Alias("kernel.typetable.state")]
    [ExportableState]
    public sealed class State
    {
        [Id(0)] public BrainType[] Features { get; set; } = [];
        [Id(1)] public Feature[] Loaded { get; set; } = [];
    }

    public Task<BrainType[]> List() => Task.FromResult<BrainType[]>([.. compiled.Addressed(contract => CompositionKernel.StillGrainType(GrainFactory, contract)), .. store.State.Features.DistinctBy(entry => entry.Name)]);

    public Task<Feature[]> Features() => Task.FromResult(store.State.Loaded);

    public async Task Load(Feature feature, BrainType[] types)
    {
        var provider = feature.Provider;
        var stamped = types.Select(type => type with { Origin = provider }).ToArray();
        var loaded = store.State.Loaded.FirstOrDefault(each => each.Name == feature.Name);
        var same = loaded == feature
            && store.State.Features.Where(entry => entry.Origin == provider).Select(entry => entry.Name)
                .SequenceEqual(stamped.Select(entry => entry.Name), StringComparer.Ordinal);
        if (same) { return; }
        store.State.Loaded = [.. store.State.Loaded.Where(each => each.Name != feature.Name), feature];
        store.State.Features = [.. store.State.Features.Where(entry => entry.Origin != provider), .. stamped];
        await store.WriteStateAsync();
    }

    public async Task Unload(string name)
    {
        if (store.State.Loaded.FirstOrDefault(each => each.Name == name) is not { } feature) { return; }
        store.State.Loaded = [.. store.State.Loaded.Where(each => each.Name != name)];
        store.State.Features = [.. store.State.Features.Where(entry => entry.Origin != feature.Provider)];
        await store.WriteStateAsync();
    }
}
