using IntoChat.OS.UI;
using IntoChat.OS.Units;

namespace IntoChat.OS.Testing;

public static class ScreenClicks
{
    public static async Task Click(this IScreen screen, string key, string? value = null)
    {
        ArgumentNullException.ThrowIfNull(screen);
        var view = await screen.Read().ConfigureAwait(false) ?? throw new ActivationRefusedException(ActivationRefusedException.UnknownNode, "The screen has no view yet.");
        await screen.Dispatch(view.CommandAt(key, value)).ConfigureAwait(false);
    }

    public static async Task ClickChild(this IScreen screen, string childPath, string key, string? value = null)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentException.ThrowIfNullOrWhiteSpace(childPath);
        var view = await screen.ReadChild(childPath).ConfigureAwait(false) ?? throw new ActivationRefusedException(ActivationRefusedException.UnknownNode, "The child has no view yet.");
        var command = view.CommandAt(key, value);
        string target;
        if (command.Target == "/")
        {
            target = ".";
        }
        else if (command.Target.StartsWith('/'))
        {
            target = command.Target[1..];
        }
        else
        {
            var inner = command.Target.StartsWith("./", StringComparison.Ordinal) ? command.Target[2..] : command.Target;
            target = inner == "." ? childPath : childPath + "/" + inner;
        }
        await screen.Dispatch(command with { Target = target }).ConfigureAwait(false);
    }
}
