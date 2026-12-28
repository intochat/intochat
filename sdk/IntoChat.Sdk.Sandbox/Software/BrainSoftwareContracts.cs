using IntoChat.Software;
using IntoChat.Sdk.Sandbox;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;
using System.Text.Json.Serialization;
using Orleans;

namespace IntoChat.Sdk.Sandbox.Software
{
    [AttributeUsage(AttributeTargets.Interface, Inherited = false)]
    public sealed class EntityContractAttribute(string entityId) : Attribute
    {
        public string EntityId { get; } = string.IsNullOrWhiteSpace(entityId)
            ? throw new ArgumentException("Entity id must not be empty.", nameof(entityId))
            : entityId;
    }
}

namespace IntoChat.Sdk.Sandbox.Software
{
    public interface ISoftwareOverride
    {
        Task<SoftwareOverride> Read();
        Task<SoftwareOverride> Apply(SoftwareOverride next);
    }

    [GenerateSerializer, Alias("software.override-changed")]
    public sealed record SoftwareOverrideChanged([property: Id(0)] SoftwareId Id) : Signal;

    [GenerateSerializer, Alias("software.brain-entry")]
    public sealed record BrainSoftwareEntry(
        [property: Id(0)] SoftwareId Id,
        [property: Id(1)] string Version,
        [property: Id(2)] string? MerkleRootCid,
        [property: Id(3)] SoftwareOverride Override,
        [property: Id(4)] DateTimeOffset InstalledAt);

    [IntoChat.Signal("software.installed")]
    public sealed record SoftwareInstalled(SoftwareId Id, string Version, string? MerkleRootCid) : Signal;

    [IntoChat.Signal("software.uninstalled")]
    public sealed record SoftwareUninstalled(SoftwareId Id) : Signal;

    public interface IBrainSoftware
    {
        Task<BrainSoftwareEntry[]> ListAsync(CancellationToken ct = default);
        Task<BrainSoftwareEntry?> GetAsync(SoftwareId id, CancellationToken ct = default);
        Task<BrainSoftwareEntry> InstallAsync(SoftwareId id, SoftwareOverride? @override = null, CancellationToken ct = default);
        Task<bool> UninstallAsync(SoftwareId id, CancellationToken ct = default);
        Task<BrainSoftwareEntry> ApplyOverrideAsync(SoftwareOverride next, CancellationToken ct = default);
    }

    [GenerateSerializer, Alias("settings.navigation-requested")]
    public sealed record SettingsNavigationRequested([property: Id(0)] string Route) : Signal;

    [JsonSourceGenerationOptions(
        WriteIndented = true,
        PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
        UseStringEnumConverter = true)]
    [JsonSerializable(typeof(BrainSoftwareEntry))]
    [JsonSerializable(typeof(BrainSoftwareEntry[]))]
    [JsonSerializable(typeof(SoftwareInstalled))]
    [JsonSerializable(typeof(SoftwareUninstalled))]
    public partial class BrainSoftwareJsonContext : JsonSerializerContext;
}
