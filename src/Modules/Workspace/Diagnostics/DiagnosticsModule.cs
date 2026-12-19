namespace IntoChat.OS.Modules.Diagnostics;

[DigitalBrain.Modules.Module(ModuleName)]
public sealed class DiagnosticsModule : DigitalBrain.Modules.Module
{
    internal const string ModuleName = "diagnostics";

    public static System.Reflection.Assembly? Contracts => null;

    public static DigitalBrain.Modules.ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [],
        Settings: [],
        Secrets: []);
}
