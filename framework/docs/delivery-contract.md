# Signal Delivery Contract

How a journaled signal reaches the neurons that hold a synapse to its publisher.

## Guarantees
Signals a neuron publishes with `Save(next, signals)` or `Publish(signal)` are written to the brain journal and delivered **at-least-once** to every subscriber. `PublishEphemeral(signal)` (and any `[EphemeralSignal]` passed to `Publish`) is not journaled and is outside this durable contract: it reaches silo-local listeners and subscribed session synapses (`runtime.session`) best-effort with sequence `0`, and is dropped if a session's pending queue is full. Durable neuron synapses never receive ephemeral offers.

## Payload
The journal keeps each signal as a `JournaledSignal`: the publisher's `NeuronId`, the publisher sequence, the typed `Signal`, the time, the trace id and the causation id. A typed reaction gets the `Signal`. An alias reaction gets a `SignalEnvelope` with the alias and the raw JSON payload.

## Ordering and dedupe
Signals of one publisher arrive in sequence order. Each subscriber keeps a cursor per source and stores it with the reaction's own save. A signal at or below the cursor is dropped as a duplicate. When a reaction throws, the cursor moves back and the signal is delivered again.

## Catch-up
A subscriber does not depend on the wake-up after an append. When it activates or is nudged, it reads the journal from its cursor forward until it reaches the end (`CatchUp` on the delivery of its host).

## Retention floor and Gap
The journal trims entries below a floor. A subscriber whose cursor is below the floor of a source receives one `Gap(Source, From, To)` signal in place of the missing signals, and rebuilds from the source's current state. On the Orleans runtime `RetentionOptions` sets the floor: `HistoryWindowAge`, `HistoryWindowSignals`.

## Dead subscribers
A cursor holds the floor back only while it is live. A cursor that has not moved for `StaleCursorAfter` stops pinning the floor. If that subscriber returns, it gets a `Gap`.

## Write-then-crash window
State, signals and the cursor move are one journal entry: durable as a whole or not at all. If the process dies after the append and before subscribers are woken, the signal is still in the journal and catch-up delivers it. A `[Synapse]` gate is the exception: its state can lag one signal behind the publisher's entry.

## Authorization
Before a synapse is created, the runtime asks the source neuron: `AdmitSynapse` gets a `SynapseRequest` with the subscriber, the signal types and the caller the runtime stamped. The default admits subscribers of the same brain. A refusal throws `UnauthorizedAccessException` and no synapse is recorded.

## Who a reaction runs as
Delivery is the brain's own work. A reaction runs as the caller whose call made the publisher publish when that caller is of the publisher's brain. When the publish served a caller of another brain, or no caller at all, the subscriber is woken as the scheduler of the brain: a visitor's identity never reaches a reaction, and the signal is delivered all the same. A reaction never runs without a caller: a catch-up that runs when an activation was woken by a message with no caller (a reminder tick) runs as the scheduler of the brain as well.

## Held synapses
A subscriber outside the brain (a client process) holds synapses through `IHeldSynapses` on the Orleans runtime and pulls instead of being handed signals. It reads in streams: a `HeldStream` names the subscriber, exactly the aliases it hears, and either one source publisher or none for the whole brain. Each distinct stream (subscriber, alias set, source) has a cursor of its own, kept in the journal as its own subscriber record, so streams one subscriber reads at the same time never move each other's cursor: one stream acknowledging or skipping a signal never passes a signal another stream has not read. `Hold` holds a stream, `Read` returns what that stream hears after its cursor (its aliases and source decide; nothing else filters), `Advance` moves that stream's cursor once it handled a signal, and `Arrival` waits for the next append that stream hears.

A stream's aliases are fixed by its identity: holding a different alias set, narrower or wider, holds a different stream that hears exactly that set. A new stream starts at the subscriber's position: the lowest cursor, still within the journal's history, among its other streams and its record from before streams had cursors of their own. So a subscriber's first stream starts at the given position or the brain's present, and every later one (a narrower or wider alias set, another publisher) continues where the subscriber stopped. The stream it replaces is not removed: once no one reads it, it stops pinning like any stale cursor. `Release` lets go of every stream of a subscriber at once.

Each stream's cursor pins the floor while it is live: `Hold` and every `Read` renew it at least every half `StaleCursorAfter`, so a reader that keeps reading pins even when nothing arrives, and only one that stopped reading for longer than `StaleCursorAfter` stops pinning; a reader behind the floor then sees `HeldPage.Trimmed`. Like every subscription, a stream on an alias also hears the signals whose type derives from that alias's type. It hears a publisher only when the reading caller passes the access gate for it and the publisher's `AdmitSynapse` admits the subscriber.

## Topologies
`TestOS.Local()` (in process, deterministic) and the Orleans host started by `SiloHost.Local()` honor the same contract.

## Stream identity
A synapse is identified by the publisher's `NeuronId` (`brain/type/key`), the signal's `[Signal]` alias and the subscriber's `NeuronId`. A brain-wide synapse has no single publisher: it reads the whole brain's journal in order. A held stream is identified by its subscriber, its alias set and its source, and its cursor is a brain position.
