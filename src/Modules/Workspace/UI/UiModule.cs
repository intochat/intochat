using DigitalBrain.Modules;

namespace IntoChat.OS.Modules.UI;

[DigitalBrain.Modules.Module(ModuleName)]
public sealed class UiModule : DigitalBrain.Modules.Module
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
