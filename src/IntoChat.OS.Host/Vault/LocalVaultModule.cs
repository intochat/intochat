using IntoChat.OS.Modules;

namespace IntoChat.OS.Host.Vault;

[Module(Id)]
public sealed class LocalVaultModule : Module
{
    public const string Id = "local-vault";
    public static ModuleManifest Manifest { get; } = new(Provides: [], Requires: [], Needs: [Need.State("vault")], Settings: [], Secrets: []);
}
