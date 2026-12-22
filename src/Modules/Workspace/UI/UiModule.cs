using IntoChat.OS.Modules;

namespace IntoChat.OS.Modules.UI;

[IntoChat.OS.Modules.Module(ModuleName)]
public sealed class UiModule : IntoChat.OS.Modules.Module
{
    internal const string ModuleName = "ui";

    public static System.Reflection.Assembly? Contracts => typeof(Controls.ICheckBoxControl).Assembly;

    public static ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [],
        Settings: [],
        Secrets: []);
}
