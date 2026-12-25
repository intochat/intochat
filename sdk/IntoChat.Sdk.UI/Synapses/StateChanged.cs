namespace IntoChat;

[Signal("synapse.state-changed")]
public sealed record StateChanged(string Neuron, string Cause) : Signal;
