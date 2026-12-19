using DigitalBrain.Modules;

namespace DigitalBrain.Runtime.Orleans;

public enum ClusteringBinding
{
    None,

    Localhost,

    AzureTable,
}

public enum GrainStoreBinding
{
    None,

    File,

    AzureBlob,

    Memory,
}

public enum RemindersBinding
{
    None,

    File,

    AzureTable,

    Memory,
}

public enum SecretsBinding
{
    None,

    MachineKey,

    KeyVault,

    HardwareCustody,
}

public enum HttpBinding
{
    None,

    Direct,

    UnixSocket,
}

public enum SandboxBinding
{
    None,

    LocalContainer,

    HostedContainer,

    ConfinedProcess,
}

public enum ModelBinding
{
    None,

    ConfiguredEndpoint,

    LocalJail,
}

public enum UiBinding
{
    None,

    LocalWeb,

    HostedWeb,

    NativeDrm,
}

public enum ClusterStoreBinding
{
    None,

    HostBound,
}

public sealed record Bindings(
    ClusteringBinding Clustering,
    GrainStoreBinding GrainStores,
    RemindersBinding Reminders,
    SecretsBinding Secrets,
    HttpBinding Http,
    SandboxBinding Sandbox,
    ModelBinding Model,
    UiBinding Ui)
{
    public ClusterStoreBinding ClusterStore { get; init; }

    public static Bindings Unbound { get; } = new(default, default, default, default, default, default, default, default);

    public bool Binds(NeedKind kind) => kind switch
    {
        NeedKind.State => GrainStores != GrainStoreBinding.None,
        NeedKind.Reminders => Reminders != RemindersBinding.None,
        NeedKind.Secrets => Secrets != SecretsBinding.None,
        NeedKind.Http => Http != HttpBinding.None,
        NeedKind.Sandbox => Sandbox != SandboxBinding.None,
        NeedKind.Model => Model != ModelBinding.None,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "This need kind has no binding."),
    };

    public bool Binds(Need need, bool clusterStoreRegistered, RuntimeOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(need);
        return IsClusterStore(need, options ?? RuntimeOptions.Default)
            ? ClusterStore == ClusterStoreBinding.HostBound && clusterStoreRegistered
            : Binds(need.Kind);
    }

    internal static bool IsClusterStore(Need need, RuntimeOptions options)
        => need.Kind == NeedKind.State && need.Name == options.ClusterGrainStorage;
}
