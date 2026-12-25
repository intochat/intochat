using Orleans;

namespace IntoChat.UI.Protocol;

[GenerateSerializer]
public sealed record ViewRef(
    [property: Id(0)] string Kind,
    [property: Id(1)] string Name);
