using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;

namespace IntoChat.Apps.Tests;

// The typed signal a view's command carries, as the screen's [On] reaction reads it.
internal static class CommandArgs
{
    public static TSignal Of<TSignal>(Command command) where TSignal : class
    {
        ArgumentNullException.ThrowIfNull(command);
        return (TSignal)RuntimeProtocol.Deserialize(command.Args ?? default, typeof(TSignal))!;
    }
}
