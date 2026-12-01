namespace DigitalBrain.UI.Controls;

/// <summary>The state of a button control neuron: only what the user triggers.</summary>
public sealed record ButtonState
{
    /// <summary>How many times the button has been clicked.</summary>
    [Showcase("""{"kind":"buttonControlView","key":"send","clickCount":0,"props":{"label":"Send","tone":"primary","isEnabled":true,"automationName":"Send message"}}""")]
    [Showcase("""{"kind":"buttonControlView","key":"locked","clickCount":2,"props":{"label":"Unavailable","isEnabled":false,"automationName":"Unavailable action"}}""")]
    public int ClickCount { get; init; }
}

/// <summary>What a button control neuron draws: its key and click count. The client draws the label, tone, icon and enabled from the child's props.</summary>
/// <param name="Key">The neuron's key, by which the client finds the control.</param>
/// <param name="ClickCount">How many times the button has been clicked.</param>
[ViewNode("buttonControlView")]
public sealed record ButtonView(string Key, int ClickCount) : Node;
