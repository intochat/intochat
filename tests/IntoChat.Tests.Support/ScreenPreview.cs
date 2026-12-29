using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.Theme;

namespace IntoChat.Tests.Support;

public static class ScreenPreview
{
    public static Node Render<TScreen, TState>(TState state)
        where TScreen : Screen<TState>, new()
        where TState : class, new()
        => new TScreen().Preview(state).Root;
}
