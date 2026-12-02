using DigitalBrain.Modules;

namespace IntoChat.OS.Modules.UI;

// The control neurons (control.*) a screen mounts as children, and the read-only legacy ui.chat reader.
[DigitalBrain.Modules.Module(UiModule.ModuleName)]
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
