using IntoChat.Access;
using IntoChat.Confirmation;
using IntoChat.UI;
using IntoChat.UI.Confirmation;

namespace IntoChat.Modules.Flutter.Views;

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
