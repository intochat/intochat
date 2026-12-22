# DigitalBrain Documentation

DigitalBrain models distributed reactive systems with four core primitives: `{IBrain, INeuron, ISynapse, Signal}`.

- [Source Coupling & Migration Inventory](src-coupling.md)

## 1. The Four Pillars (`DigitalBrain`)

| Pillar | Primary Types | Role |
|---|---|---|
| **Brain** | `IBrain`, `Brain`, `BrainId`, `BrainOptions` | Owns neuron runtime, synapse graph, signal propagation, stream subscriptions, and reward learning. |
| **Neuron** | `INeuron`, `NeuronBase`, `NeuronId`, `NeuronDescriptor`, `INeuronRuntime` | Addressable unit (`BrainId`, `Type`, `Key`) with an activation `Threshold` and `ReactAsync(stimuli, ct)` returning `IAsyncEnumerable<Signal>`. |
| **Synapse** | `ISynapse`, `Synapse`, `NeuronTarget`, `SynapseContext`, `SynapseEffect` | Routes or vetoes signals (`NeuronTarget.All`, `NeuronTarget.Of(id)`, `NeuronTarget.OfType(type)`, `NeuronTarget.OfAddress(type, key)`). `Evaluate` computes `SynapseEffect`; `Adapt` updates weights from reward. |
| **Signal** | `Signal`, `SignalEnvelope`, `SignalTypes`, `StimulusOptions`, `BrainEvent<TSignal>` | Immutable `abstract record Signal` payloads dispatched in propagation waves and published to `ISignalStream` topics. |

### Propagation, Learning & Streams

- **Wave Propagation (`SignalPropagator`)**: External stimuli (`StimulateAsync` / `AskAsync` / `PublishAsync`) enter at hop `0` and propagate across matching `ISynapse` edges up to `BrainOptions.DefaultMaxHops` and `BrainOptions.DefaultMaxFrontier`. Any synapse returning `SynapseEffect.Block` vetoes activation of that target for the wave.
- **Reward Learning (`SynapseLearning`)**: Each trace records activated synapses and hop attenuation; `IBrain.LearnAsync(traceId, reward, ct)` adapts contributing synapses with exponential hop decay.
- **Streams (`ISignalStream`, `InMemorySignalStream`)**: `IBrain.On<TSignal>(...)` reads durable `BrainEvent<TSignal>` records with post-yield cursor commits (`subscriptionId`, `resumeAfterCursor`).

## 2. Orleans Distributed Runtime (`DigitalBrain.Runtime.Orleans`)

`UseDigitalBrainOrleans(configureBrain: ...)` registers the cluster runtime with Native-AOT wire contracts (`[GenerateSerializer, Immutable]` DTOs + `OrleansUtf8Payload` backed by `DigitalBrainJsonContext`):

- **`BrainGraphGrain`** (`[BrainAffinePlacement]`, key = `brainId.Value`): Single canonical owner for a brain's `InMemorySynapseGraph` (persisted `NeuronDescriptor`s and `ISynapse`s) and `SynapseLearning`. Hydrates state in `OnActivateAsync`, runs `StepHopAsync` and `LearnAsync` on the grain turn, and eliminates cross-silo split-brain.
- **`NeuronActivationGrain`** (`[BrainAffinePlacement]`, key = `"{brain}/{type}/{key}"`): Hosts an active `INeuron` instance (from `OrleansNeuronRegistry` factories or locally mounted instances) and runs `ReactAsync` on the grain turn.
- **`SignalTopicGrain`** (`[BrainAffinePlacement]`, key = `"{brain}:{signalType}"`): Owns a bounded ring buffer (`MaxRetainedPerTopic = 4096`), monotonic sequence numbers, `[OneWay]` `ISignalTopicObserver` push notifications, and durable cursor persistence via `IBrainPersistenceStore`.
- **`BrainAffinePlacementDirector`**: Extracts the brain prefix before `'/'` or `':'` so `BrainGraphGrain`, `NeuronActivationGrain`, and `SignalTopicGrain` co-locate on the same silo for a given `BrainId`.

## 3. Testing (`DigitalBrain.Testing`)

- **`TestBrainHost`**: Deterministic host wrapping `Brain` (`IBrain`) and `FakeTimeProvider`, with `StimulateAndRecordAsync`, `GetSynapseEffectiveWeightAsync`, `AssertSynapseEffectiveWeightAsync`, `AssertFired`, `AssertNotActivated`, `AssertLearnedDeltaPositiveAsync`, and `AssertLearnedDeltaNegativeAsync`.
- **`DelegateNeuron`**: Lightweight `NeuronBase` wrapper for inline test reactions.

## 4. Analyzers & Source Generators (`DigitalBrain.Analyzers`)

| Rule / Generator | Enforcement |
|---|---|
| `ModuleRegistryGenerator` | Discovers `[Module]` classes across referenced assemblies and populates `[GeneratedModuleRegistry]` methods. |
| `AotPreservationGenerator` | Emits AOT proxy and JSON metadata preservation for neuron contracts, signals, states, and Orleans serializers. |
| `DB0001` | `[Module]` classes must declare `[Module(id)]` and `public static ModuleManifest Manifest`. |
| `DB0003` | `DigitalBrain` identity types (`Signal`, `INeuron`, `ISynapse`, `[Module]`, `[Neuron]`) must not carry Orleans attributes. |
| `DB0030` | Disallows direct `NullLogger` calls/fields; inject `ILogger<T>` (optional `?? NullLogger<T>.Instance` fallback). |
| `DB0031` | Cross-brain contract interfaces and methods must satisfy `[Shareable]` rules. |
| `DB0032` | `[Reentrant]` neurons must provide a `Justification` of at least 10 characters. |
| `DB0033` | Detects synchronous contract call cycles across turns. |
| `DB0050` | Forbids `ConfigureAwait(false)` inside `INeuron` / `NeuronBase` / `[TurnBound]` grain turns. |
| `DB0052` | Guards custody and secret-sealer paths against raw `KeyFileMachineKeyProtector` or unguarded temp paths. |
| `DB0060`–`DB0064` | Hygiene laws: zero comments (`DB0060`), `<= 250` lines/file (`DB0061`), `<= 30` lines/method (`DB0062`), `sealed` test classes (`DB0063`), no `#pragma warning disable` or empty `catch` (`DB0064`). |
