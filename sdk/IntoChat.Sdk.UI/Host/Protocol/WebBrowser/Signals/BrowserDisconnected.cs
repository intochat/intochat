namespace IntoChat.Sdk.UI.Host.Protocol.WebBrowser.Signals;

[Signal("ui.browser-disconnected")]
public sealed record BrowserDisconnected(string Name, string SessionId) : DigitalBrain.Signal;
