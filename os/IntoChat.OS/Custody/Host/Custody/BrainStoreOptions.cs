namespace IntoChat.Kernel.Platform;

public sealed class OsBrainStoreOptions
{
    public const string Key = IntoChat.Host.Configuration.IntoChatOSNames.BrainStorageConfigurationKey;
    public string Directory { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat", "state");
    public IntoChat.Sdk.Sandbox.Hosting.MasterKeyCustodyKind Custody { get; set; }
}
