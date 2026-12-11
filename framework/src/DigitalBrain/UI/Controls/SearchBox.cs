namespace DigitalBrain.UI.Controls;

/// <summary>The state of a search box control neuron (WinUI's AutoSuggestBox / SearchBox): only what the user types.</summary>
public sealed record SearchBoxState
{
    /// <summary>The active search query text.</summary>
    [Showcase("""{"kind":"searchBoxView","key":"filter","query":"","props":{"placeholder":"Search skills and apps…","isEnabled":true,"automationName":"Search skills and apps"}}""")]
    [Showcase("""{"kind":"searchBoxView","key":"active-search","query":"aspire","props":{"placeholder":"Filter items…","value":"aspire","isEnabled":true,"automationName":"Filter items"}}""")]
    public string Query { get; init; } = "";
}

/// <summary>What a search box neuron draws: its key and current query text.</summary>
/// <param name="Key">The neuron's key, by which the client finds the control.</param>
/// <param name="Query">The current query text.</param>
[ViewNode("searchBoxView")]
public sealed record SearchBoxView(string Key, string Query = "") : Node;
