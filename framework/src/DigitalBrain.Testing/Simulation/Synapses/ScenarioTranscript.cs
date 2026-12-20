using DigitalBrain.Kernel;
using DigitalBrain.Units;

namespace DigitalBrain.Testing.Synapses;

public sealed record ScenarioTranscript(
    bool Passed, IReadOnlyList<ScenarioEvent> Events, IReadOnlyList<string> Failures, IReadOnlyList<string> Consented, IReadOnlyList<PublishedView> Views);

public sealed record ScenarioEvent(int Step, JournaledSignal Signal);
