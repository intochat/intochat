namespace IntoChat.OS.Modules.Diagnostics;

[IntoChat.OS.Modules.Module(ModuleName)]
public sealed class DiagnosticsModule : IntoChat.OS.Modules.Module
{
    internal const string ModuleName = "diagnostics";

    public static System.Reflection.Assembly? Contracts => null;

    public static IntoChat.OS.Modules.ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [],
        Settings: [],
        Secrets: []);
}
