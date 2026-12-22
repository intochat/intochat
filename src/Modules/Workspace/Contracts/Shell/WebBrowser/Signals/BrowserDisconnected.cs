using DigitalBrain;

namespace IntoChat.Modules.Flutter.WebBrowser.Signals;

[Signal("ui.browser-disconnected")]
public sealed record BrowserDisconnected(string Name, string SessionId) : DigitalBrain.Signal;
