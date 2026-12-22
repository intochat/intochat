using IntoChat.UI;

namespace IntoChat.Modules.UI.Controls;

public static class ScreenControlExtensions
{
    public static ScreenControlKit Controls<TState>(this Screen<TState> screen) where TState : class, new()
    {
        ArgumentNullException.ThrowIfNull(screen);
        return new ScreenControlKit(screen.MountControlFromExtension);
    }
}
