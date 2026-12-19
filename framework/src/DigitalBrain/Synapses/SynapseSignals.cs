using DigitalBrain.Neurons;
using DigitalBrain.Units;

namespace DigitalBrain;

[Signal("synapse.view-changed")]
public sealed record ViewChanged(string Alias, long Generation) : Signal;

[Signal("synapse.started")]
[EphemeralSignal]
public sealed record SynapseStarted(string Neuron, string Function, string Signal) : Signal;

[Signal("synapse.finished")]
[EphemeralSignal]
public sealed record SynapseFinished(string Neuron, string Function, string Outcome, double ElapsedMs) : Signal;

[Signal("synapse.failed")]
public sealed record SynapseFailed(string Alias, string Function, string Cause, string? CauseId, string Error, string Message) : Signal;

[Signal("synapse.state-changed")]
public sealed record StateChanged(string Neuron, string Cause) : Signal;
