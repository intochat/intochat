using DigitalBrain;

namespace IntoChat.Modules.Flutter.WebBrowser.Signals;

[Signal("ui.browser-connected")]
public sealed record BrowserConnected(string Name, string SessionId) : DigitalBrain.Signal;
