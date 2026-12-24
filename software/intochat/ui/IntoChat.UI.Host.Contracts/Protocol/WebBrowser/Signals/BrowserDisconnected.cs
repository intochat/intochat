namespace IntoChat.UI.Protocol.WebBrowser.Signals;

[Signal("ui.browser-disconnected")]
public sealed record BrowserDisconnected(string Name, string SessionId) : DigitalBrain.Signal;
