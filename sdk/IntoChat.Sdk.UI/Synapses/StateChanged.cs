using IntoChat.Sdk.UI.Rules;
using IntoChat;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Orleans;
namespace IntoChat.Sdk.UI.Synapses;

[GenerateSerializer, Alias("sdk.state-changed")]
[Signal("synapse.state-changed")]
public sealed record StateChanged(
    [property: Id(0)] string Neuron,
    [property: Id(1)] string Cause) : Signal;
