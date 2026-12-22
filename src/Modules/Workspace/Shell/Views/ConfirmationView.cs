using IntoChat.OS.Access;
using IntoChat.OS.Confirmation;
using IntoChat.OS.UI;
using IntoChat.OS.UI.Confirmation;

namespace IntoChat.OS.Modules.Flutter.Views;

internal static class ConfirmationView
{
    public static View Render(ConfirmationInbox inbox, Caller? caller, string scope)
    {
        var human = ShellPresenceGate.IsOwnerInPerson(caller, scope);
        Node[] cards = [.. inbox.Pending.Select(request =>
            (Node)ConfirmView.For(request.PlanId, request.Plan.Title, request.Plan.Body, request.Plan.Expiry, human))];
        return new("Confirmations", new Column(cards));
    }
}
