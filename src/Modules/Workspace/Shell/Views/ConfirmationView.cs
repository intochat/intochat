using DigitalBrain.Capabilities;
using DigitalBrain.Confirmation;
using DigitalBrain.UI.Confirmation;

namespace IntoChat.OS.Modules.Flutter.Views;

// A host-owned leaf: its buttons go straight to the runtime inbox on the viewer's HTTP session.
internal static class ConfirmationView
{
    public static DigitalBrain.UI.View Render(ConfirmationInbox inbox, DigitalBrain.Access.Caller? caller, DigitalBrain.BrainId brain)
    {
        // The answer buttons are the owner's, in person: the inbox refuses anyone else's answer.
        var human = caller is not null && caller.IsPersonInPerson(brain) && caller.IsOwnerPresent;
        DigitalBrain.UI.Node[] cards = [.. inbox.Pending.Select(request =>
            (DigitalBrain.UI.Node)ConfirmView.For(request.PlanId, request.Plan.Title, request.Plan.Body, request.Plan.Expiry, human))];
        return new("Confirmations", new DigitalBrain.UI.Column(cards));
    }
}
