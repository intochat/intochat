using System.ComponentModel;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;

namespace IntoChat.Sdk.AI.Ino;

[NeuronAlias("focus", Formerly = ["ino.focus", "IntoChat.Modules.Apps.IInoFocus"]), DefaultNeuronType("ino.focus"), DefaultNeuronKey(DefaultKey)]
public interface IFocus
{
    const string DefaultKey = "ino/focus";

    const string ContextKey = "context/ui.focus", EntryName = "ui.focus";

    [Description("Point the user at a UI component or window without opening or changing it.")]
    Task<InoToolResult> Point(string target, FocusTone tone, string reason, FocusAction? action = null);

    Task<InoToolResult> Clear();

    Task<InoToolResult> Show(string title, string node);
}
