using IntoChat.OS.Invocation;
using IntoChat.OS.UI;

namespace IntoChat.OS.Apps.Tests;

// The typed signal a view's command carries, as the screen's [On] reaction reads it.
internal static class CommandArgs
{
    public static TSignal Of<TSignal>(Command command) where TSignal : class
    {
        ArgumentNullException.ThrowIfNull(command);
        return (TSignal)RuntimeProtocol.Deserialize(command.Args ?? default, typeof(TSignal))!;
    }
}
