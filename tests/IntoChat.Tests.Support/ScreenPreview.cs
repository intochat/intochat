using System.Reflection;
using IntoChat.UI;

namespace IntoChat.Tests.Support;

public static class ScreenPreview
{
    public static Node Render<TScreen, TState>(TState state)
        where TScreen : Screen<TState>, new()
        where TState : class, new()
    {
        var screen = new TScreen();
        var method = typeof(Screen<TState>).GetMethod("RenderDetached", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var view = (View)method.Invoke(screen, [state])!;
        return view.Body;
    }
}
