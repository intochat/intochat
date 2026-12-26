using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.WebView;
using IntoChat.Sdk.UI.Host.Protocol.Shared;
using IntoChat.Sdk.UI.Protocol;
namespace IntoChat.Sdk.UI.Host.Protocol;

public static class UiParts
{
    public static string NameOf(string key, string part) => key + "/" + part;
}
