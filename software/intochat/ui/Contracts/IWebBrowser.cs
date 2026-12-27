using System.Text.Json.Serialization;
using IntoChat.Contracts;
using Orleans.Concurrency;

namespace IntoChat.Software.UI.Contracts;

[NeuronAlias("webbrowser"), DefaultNeuronType(UIVocabulary.WebBrowserType)]
internal interface IWebBrowser
{
    Task Navigate(string uri, string? title = null);
    Task Configure(string playwrightKey);
    [ReadOnly] Task<WebBrowserView> Read();
}

[JsonConverter(typeof(JsonStringEnumConverter<BrowserConnection>))]
internal enum BrowserConnection { Waiting, Attached, Unavailable, Failed }

internal sealed class WebBrowserView
{
    public string Name { get; set; } = "";
    public int Version { get; set; }
    public string Uri { get; set; } = "";
    public string Title { get; set; } = "";
    public BrowserConnection Connection { get; set; }
    public string Error { get; set; } = "";
    public string ActualUrl { get; set; } = "";
}
