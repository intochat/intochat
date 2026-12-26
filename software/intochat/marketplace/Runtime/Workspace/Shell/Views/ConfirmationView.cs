using IntoChat.Software.Marketplace.Runtime.Workspace.Shell.Shared;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Tools.Confirmation;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using IntoChat.Sdk.UI.Host.Protocol.Confirmation;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Shell.Views;

internal static class ConfirmationView
{
    public static View Render(ConfirmationRequested[] pending, Caller? caller, string scope)
    {
        var human = ShellPresenceGate.IsOwnerInPerson(caller, scope);
        Node[] cards = [.. pending.Select(item =>
            (Node)ConfirmView.For(item.Request.Id, item.Request.Title, item.Request.Body, item.Request.Timeout ?? ConfirmationRequest.DefaultTimeout, human))];
        return new("Confirmations", new Column(cards));
    }
}
