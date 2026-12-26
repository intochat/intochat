namespace IntoChat.Sdk.UI.Host.Protocol.WebBrowser.Signals;

[Signal("ui.browser-connected")]
public sealed record BrowserConnected(string Name, string SessionId) : DigitalBrain.Signal;
