namespace IntoChat;

[GenerateSerializer, Alias("sdk.view-changed")]
[Signal("synapse.view-changed")]
public sealed record ViewChanged(
    [property: Id(0)] string Alias,
    [property: Id(1)] long Generation) : Signal;
