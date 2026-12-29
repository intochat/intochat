using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Software.UI.Contracts;
namespace IntoChat.Software.UI.Internal;

internal interface IUiRootProvider
{
    string? ActivationApp => null;
    string? ShellMode => null;
    Task<ViewRef> Connect(CancellationToken cancellationToken);
}
