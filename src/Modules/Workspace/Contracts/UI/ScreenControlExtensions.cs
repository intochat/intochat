using DigitalBrain;

namespace IntoChat.OS.Modules.UI.Controls;

/// <summary>Exposes <c>this.Controls()</c> on any <see cref="Screen{TState}"/> so apps mount WinUI-grade control neurons in one fluent call.</summary>
public static class ScreenControlExtensions
{
    /// <summary>Returns the <see cref="ScreenControlKit"/> bound to <paramref name="screen"/> during <c>Render</c>.</summary>
    public static ScreenControlKit Controls<TState>(this Screen<TState> screen) where TState : class, new()
    {
        ArgumentNullException.ThrowIfNull(screen);
        return new ScreenControlKit(screen.MountControlFromExtension);
    }
}
