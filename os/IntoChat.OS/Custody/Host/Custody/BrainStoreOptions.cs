namespace IntoChat.Kernel.Platform;

public sealed class OsBrainStoreOptions
{
    public const string Key = IntoChat.Host.Configuration.IntoChatOSNames.BrainStorageConfigurationKey;

    /// <summary>Empty until the host fills in the home's state folder.</summary>
    public string Directory { get; set; } = string.Empty;

    public IntoChat.Sdk.Sandbox.Hosting.MasterKeyCustodyKind Custody { get; set; }
}
