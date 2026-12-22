# DigitalBrain

DigitalBrain is a minimal, Native-AOT-compatible C# framework built around four irreducible domain pillars:

- **`IBrain`** — Addressable reactive graph (`BrainId`), managing mounted neurons, synapse topology, wave propagation, streams, and reward learning.
- **`INeuron`** — Addressable compute unit (`NeuronId(BrainId, Type, Key)`, `Threshold`, `ReactAsync`) activated on demand.
- **`ISynapse`** — Typed edge (`string Id`, `NeuronTarget Source`, `NeuronTarget Target`, `Evaluate`, `Adapt`) connecting external stimuli and neuron outputs to target neurons, with optional gating/veto (`SynapseEffect.Block`) and Hebbian adaptation.
- **`Signal`** — Immutable typed event (`public abstract record Signal;`) carried inside `SignalEnvelope` and emitted to subscribers as `BrainEvent<TSignal>`.

## Packages (`framework/DigitalBrain.slnx`)

| Package | Purpose |
|---|---|
| `DigitalBrain` | Core 4-pillar kernel (`IBrain`, `INeuron`, `ISynapse`, `Signal`), wave propagation, Hebbian learning, in-memory graph and streams. Zero Orleans dependency, `IsAotCompatible=true`. |
| `DigitalBrain.Runtime.Orleans` | Distributed Orleans runtime: `BrainGraphGrain`, `NeuronActivationGrain`, `SignalTopicGrain`, brain-affine placement, and `IBrainPersistenceStore`. `IsAotCompatible=true`. |
| `DigitalBrain.Testing` | Deterministic test host (`TestBrainHost`), `DelegateNeuron`, and wave/learning assertion helpers. |
| `DigitalBrain.Analyzers` | Roslyn analyzers (`DB0001`, `DB0003`, `DB0030`–`DB0033`, `DB0050`, `DB0052`, `DB0060`–`DB0064`) and source generators (`ModuleRegistryGenerator`, `AotPreservationGenerator`). |

> Legacy IntoChat-coupled packages (`DigitalBrain.Identity.Local` and `DigitalBrain.Runtime.Http`) are isolated from `framework/DigitalBrain.slnx` and remain in `Intochat.OS.slnx` while `src/` completes migration. See [docs/src-coupling.md](docs/src-coupling.md).

## Quick Example (`Calculator`)

```csharp
public sealed record CalculateRequested(double Left, CalculatorOp Operation, double Right) : Signal;
public sealed record CalculationCompleted(double Result) : Signal;

public sealed record DivideByZeroVetoSynapse(
    string Id,
    NeuronTarget Source,
    NeuronTarget Target) : ISynapse
{
    public SynapseEffect Evaluate(in SynapseContext context)
        => context.Stimulus.Payload is CalculateRequested { Operation: CalculatorOp.Divide, Right: 0d }
            ? SynapseEffect.Block
            : SynapseEffect.None;
}
```

Mount `CalculatorNeuron`, wire a routing `Synapse` plus the `DivideByZeroVetoSynapse`, and stimulate through `TestBrainHost`:

```csharp
await using var host = TestBrainHost.Create("calc-test");
await CalculatorBrainWiring.MountCalculatorAsync(host.Brain);

var reply = await host.Brain.AskAsync<CalculationCompleted>(
    new CalculateRequested(7d, CalculatorOp.Add, 5d));

Assert.Equal(12d, reply.Result);
```

See [`examples/Calculator/CalculatorBrain.cs`](examples/Calculator/CalculatorBrain.cs) and [`examples/Calculator.Tests.Unit/CalculatorFacts.cs`](examples/Calculator.Tests.Unit/CalculatorFacts.cs).

## Documentation

- [Architecture & API Guide](docs/README.md)
- [`src/` Coupling & Migration Inventory](docs/src-coupling.md)
- [Contributing](CONTRIBUTING.md)

## License

[MIT](LICENSE).
