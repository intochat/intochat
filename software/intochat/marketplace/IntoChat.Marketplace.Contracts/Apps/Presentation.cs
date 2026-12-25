using IntoChat.UI.Protocol;

namespace IntoChat.Modules.Apps;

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
