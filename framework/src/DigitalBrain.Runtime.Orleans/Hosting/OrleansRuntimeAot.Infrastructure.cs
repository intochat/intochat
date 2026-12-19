using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Capabilities.Identity;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Metadata;
using Orleans.Runtime;
using Orleans.Versions.Compatibility;
using Orleans.Versions.Selector;

namespace DigitalBrain.Runtime.Orleans.Hosting;

public static partial class OrleansRuntimeAot
{
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Explicit closed-generic AOT registration table replacing Orleans open-generic reflection codecs/copiers.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Explicit closed-generic AOT registration table replacing Orleans open-generic reflection codecs/copiers.")]
    private static void RegisterPrimitives(IServiceCollection services)
    {
        Add<bool>(services);
        Add<int>(services);
        Add<long>(services);
        Add<uint>(services);
        Add<ulong>(services);
        Add<double>(services);
        Add<string>(services);
        Add<string[]>(services);
        Add<object>(services);
        Add<object[]>(services);
        Add<byte[]>(services);
        Add<Guid>(services);
        Add<DateTimeOffset>(services);
        Add<TimeSpan>(services);
        Add<JsonElement>(services);
        Add<Nullable<JsonElement>>(services);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Explicit closed-generic AOT registration table replacing Orleans open-generic reflection codecs/copiers.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Explicit closed-generic AOT registration table replacing Orleans open-generic reflection codecs/copiers.")]
    private static void RegisterOrleansInfrastructure(IServiceCollection services)
    {
        Add<MembershipTableData>(services);
        Add<MembershipEntry[]>(services);
        Add<TableVersion>(services);
        Add<SiloAddress>(services);
        Add<List<GrainId>>(services);
        Add<List<DetailedGrainStatistic>>(services);
        Add<DetailedGrainStatistic[]>(services);
        Add<List<Tuple<GrainId, string, int>>>(services);
        Add<SiloRuntimeStatistics>(services);
        Add<SiloRuntimeStatistics[]>(services);
        Add<SimpleGrainStatistic[]>(services);
        Add<ClusterManifest>(services);
        Add<GrainManifest>(services);
        Add<Dictionary<SiloAddress, SiloStatus>>(services);
        Add<List<GrainCallFrequency>>(services);
        Add<IndirectProbeResponse>(services);
        RegisterOrleansInfrastructureTail(services);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Explicit closed-generic AOT registration table replacing Orleans open-generic reflection codecs/copiers.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Explicit closed-generic AOT registration table replacing Orleans open-generic reflection codecs/copiers.")]
    private static void RegisterOrleansInfrastructureTail(IServiceCollection services)
    {
        Add<global::Orleans.Concurrency.Immutable<List<GrainAddress>>>(services);
        Add<global::Orleans.Concurrency.Immutable<List<GrainId>>>(services);
        Add<ImmutableDictionary<SiloAddress, (ImmutableHashSet<GrainId>, long)>>(services);
        Add<(EnumerationResult, object)>(services);
        Add<Dictionary<GrainInterfaceType, CompatibilityStrategy>>(services);
        Add<CompatibilityStrategy>(services);
        Add<Dictionary<GrainInterfaceType, VersionSelectorStrategy>>(services);
        Add<VersionSelectorStrategy>(services);
        Add<IGrainReminder>(services);
        Add<List<IGrainReminder>>(services);
        Add<ReminderEntry>(services);
        Add<ReminderTableData>(services);
        Add<Member>(services);
        Add<IntegrationSnapshot>(services);
        Add<ReleasedIntegration>(services);
    }
}
