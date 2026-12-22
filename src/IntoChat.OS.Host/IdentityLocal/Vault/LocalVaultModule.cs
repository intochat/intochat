using DigitalBrain.Capabilities;
using DigitalBrain.Modules;

namespace DigitalBrain.Identity.Local.Vault;

[Module(Id)]
public sealed class LocalVaultModule : Module
{
    public const string Id = "local-vault";
    public static ModuleManifest Manifest { get; } = new(Provides: [], Requires: [], Needs: [Need.State("vault")], Settings: [], Secrets: []);
}
