using DigitalBrain.Capabilities;
using DigitalBrain.Modules;

namespace DigitalBrain.Identity.Local.Directory;

[Module(Id)]
public sealed class LocalDirectoryModule : Module
{
    public const string Id = "local-directory";
    public static ModuleManifest Manifest { get; } = new(Provides: [], Requires: [], Needs: [Need.State("directory")], Settings: [], Secrets: []);
}
