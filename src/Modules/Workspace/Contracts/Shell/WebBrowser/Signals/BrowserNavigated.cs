using DigitalBrain;

namespace IntoChat.OS.Modules.Flutter.WebBrowser.Signals;

[Signal("ui.browser-navigated")]
public sealed record BrowserNavigated(string Name, string Uri) : DigitalBrain.Signal;

[Signal("ui.browser-configured")]
public sealed record BrowserConfigured(string Name, string PlaywrightKey) : DigitalBrain.Signal;
