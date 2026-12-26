using System.Globalization;
using IntoChat.Sdk.UI.Nodes;

namespace IntoChat.Sdk.UI.Host.Protocol.Confirmation;

public static class ConfirmView
{
    public const string ConfirmationsNeuronKey = "confirmations";
    public const string ResolveOperation = "Resolve";
    public const string WaitingText = "Waiting for you to approve.";
    public const string ApprovalKey = "confirm";

    public static Panel For(string planId, string title, string body, TimeSpan expiry, bool viewerIsHuman)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(planId);
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(body);
        var minutes = Math.Max(1, (int)Math.Round(expiry.TotalMinutes));
        var children = new List<Node>
        {
            new Text(string.Create(CultureInfo.InvariantCulture, $"This request expires in {minutes} {(minutes == 1 ? "minute" : "minutes")}.")),
        };
        if (!viewerIsHuman) { children.Add(new Text(WaitingText)); }
        children.Add(new ApprovalCard(ApprovalKey, planId, title, body, [], Resolve: viewerIsHuman ? new Resolve(planId) : null));
        return new Panel($"confirm:{planId}", children, title, body);
    }
}
