using DigitalBrain.Modules;

namespace IntoChat.OS.Modules.Identity;

[Module("authority")]
public sealed class AuthorityPlainNeurons : Module
{
    public static ModuleManifest Manifest { get; } = new(Provides: [], Requires: [], Needs: [], Settings: [], Secrets: []);
}
