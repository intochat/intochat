using DigitalBrain.UI;

namespace IntoChat.OS.UI;

public static class ScreenPreview
{
    public static TResult With<TScreen, TResult>(Func<TScreen, TResult> action) where TScreen : class, new()
        => action(Activator.CreateInstance<TScreen>());

    public static TResult With<TScreen, TResult>(TScreen screen, Func<TScreen, TResult> action) where TScreen : class
        => action(screen);
}
