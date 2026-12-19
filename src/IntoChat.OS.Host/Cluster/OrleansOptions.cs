using DigitalBrain.Modules.Options;
using IntoChat.OS.Host.Configuration;

namespace IntoChat.OS.Host.Cluster;

public sealed class OrleansOptions : IModuleOptions
{
    public string GrainStateContainer { get; set; } = IntoChatOSNames.GrainStateContainer;

    public AzuriteOptions Azurite { get; set; } = new();

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(GrainStateContainer)) { throw new InvalidOperationException("GrainStateContainer is required."); }
        ArgumentNullException.ThrowIfNull(Azurite);
    }
}

public sealed class AzuriteOptions
{
    public bool Enabled { get; set; }
    public bool PersistentStorage { get; set; } = true;
    public string? DataVolume { get; set; }
}
