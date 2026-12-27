namespace IntoChat.Sdk.UI.Signals;

[GenerateSerializer, Alias("sdk.state-changed")]
[Signal("synapse.state-changed")]
public sealed record StateChanged(
    [property: Id(0)] string Neuron,
    [property: Id(1)] string Cause) : Signal;
