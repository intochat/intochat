using System.ComponentModel;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Apps;

[NeuronAlias("focus", Formerly = ["ino.focus", "IntoChat.OS.Modules.Apps.IInoFocus"]), DefaultNeuronType("ino.focus"), DefaultNeuronKey(DefaultKey)]
public interface IFocus
{
    const string DefaultKey = "ino/focus";

    const string ContextKey = "context/ui.focus", EntryName = "ui.focus";

    [Description("Point the user at a UI component or window without opening or changing it.")]
    [CoreTool]
    Task<InoToolResult> Point(string target, FocusTone tone, string reason, FocusAction? action = null);

    Task<InoToolResult> Clear();

    Task<InoToolResult> Show(string title, string node);
}
