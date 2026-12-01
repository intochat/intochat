using System.Reflection;
using DigitalBrain.Modules;

namespace IntoChat.OS.Modules.RelateDb;

[DigitalBrain.Modules.Module(ManifestName)]
public sealed class RelateDbModule : DigitalBrain.Modules.Module
{
    internal const string ManifestName = "relate";

    public static ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [],
        Settings: [],
        Secrets: []);

    public static Assembly? Contracts => typeof(IRelateGraph).Assembly;
}
