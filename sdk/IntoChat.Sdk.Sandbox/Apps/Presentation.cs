using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.WebView;
using IntoChat.Sdk.UI.Host.Protocol;
using IntoChat.Sdk.UI.Host.Protocol.Shared;
using IntoChat.Sdk.UI.Protocol;

namespace IntoChat.Sdk.Sandbox.Apps;

[GenerateSerializer]
public sealed record Sphere([property: Id(0)] string Icon, [property: Id(1)] string[] BlackboardKeys);

[GenerateSerializer]
public sealed record Presentation(
    [property: Id(0)] Sphere? Sphere = null,
    [property: Id(1)] ViewRef? Side = null,
    [property: Id(2)] ViewRef? Main = null,
    [property: Id(3)] PresentationView[]? Views = null);

[GenerateSerializer]
public sealed record PresentationView([property: Id(0)] string Id, [property: Id(1)] ViewRef Root);

[GenerateSerializer]
public sealed record AppPresentation(
    [property: Id(0)] long ProgramRevision,
    [property: Id(1)] long Revision,
    [property: Id(2)] Presentation? Root,
    [property: Id(3)] string? Error,
    [property: Id(4)] Dictionary<string, string> Blackboard);
