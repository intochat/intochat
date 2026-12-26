using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;

namespace IntoChat.Tests.Support;

public static class ScreenPreview
{
    public static Node Render<TScreen, TState>(TState state)
        where TScreen : Screen<TState>, new()
        where TState : class, new()
        => new TScreen().Preview(state).Root;
}
