using IntoChat.UI;

namespace IntoChat.Tests.Support;

public static class ScreenPreview
{
    public static Node Render<TScreen, TState>(TState state)
        where TScreen : ScreenGrainBase<TState>, new()
        where TState : class, new()
        => new TScreen().Preview(state).Root;
}
