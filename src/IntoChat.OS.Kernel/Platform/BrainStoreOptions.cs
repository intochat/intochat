using DigitalBrain.Identity.Local.Custody;
namespace IntoChat.OS.Kernel.Platform;

public sealed class OsBrainStoreOptions
{
    public const string Key = IntoChat.OS.Host.Configuration.IntoChatOSNames.BrainStorageConfigurationKey;
    public string Directory { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat", "state");
    public DigitalBrain.Identity.Local.Custody.MasterKeyCustodyKind Custody { get; set; }
}
