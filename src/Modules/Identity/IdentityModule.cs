using DigitalBrain;
using DigitalBrain.Capabilities;
using DigitalBrain.Modules;

namespace IntoChat.OS.Modules.Identity;

[Module(Id)]
public sealed class IdentityModule : Module
{
    public const string Id = "identity";

    public static System.Reflection.Assembly? Contracts { get; } = typeof(Contracts.Accounts.IIdentityClient).Assembly;

    public static ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [],
        Settings: [],
        Secrets: []);
}
