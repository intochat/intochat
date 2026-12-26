namespace IntoChat.Sdk.UI.Host.Protocol.WebBrowser.Signals;

[Signal("ui.browser-navigated")]
public sealed record BrowserNavigated(string Name, string Uri) : DigitalBrain.Signal;

[Signal("ui.browser-configured")]
public sealed record BrowserConfigured(string Name, string PlaywrightKey) : DigitalBrain.Signal;
