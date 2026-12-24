namespace IntoChat.UI.Protocol.WebBrowser.Signals;

[Signal("ui.browser-connected")]
public sealed record BrowserConnected(string Name, string SessionId) : DigitalBrain.Signal;
