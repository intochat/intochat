using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.WebView;
using IntoChat.Sdk.UI.Host.Protocol;
using IntoChat.Sdk.UI.Host.Protocol.Shared;
using Orleans;

namespace IntoChat.Sdk.UI.Protocol;

[GenerateSerializer]
public sealed record ViewRef(
    [property: Id(0)] string Kind,
    [property: Id(1)] string Name);
