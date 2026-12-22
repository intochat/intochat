using IntoChat.OS.Modules;

namespace IntoChat.OS.Host.Directory;

[Module(Id)]
public sealed class LocalDirectoryModule : Module
{
    public const string Id = "local-directory";
    public static ModuleManifest Manifest { get; } = new(Provides: [], Requires: [], Needs: [Need.State("directory")], Settings: [], Secrets: []);
}
