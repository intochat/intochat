# Policies

A policy is a limit a person has approved on an action a module performs. Each brain has one policies neuron.

## Actions

A module declares the actions that can be limited in its manifest (`ModuleManifest.Actions`).
An `ActionDescriptor` has a `Name` (`{module}.{verb}`), a `Description` and an optional `AmountUnit` such as `USD`.

## Rules

A `PolicyRule` limits one action:

- `Measure`: `PolicyMeasure.Count` counts calls. `PolicyMeasure.Sum` sums the amount in the action's unit.
- `Window`: a `PolicyWindow` of kind `None` (each call), `Day`, `Week`, `Month` or `Rolling` (at least one hour).
- `Limit`: the cap inside the window.
- `Condition`: an optional `PolicyCondition` on a string fact, with `PolicyOp` `Equals`, `Contains`, `StartsWith` or `EndsWith`.
- `Text`: the sentence shown to the person. `PolicyGrammar` validates a rule and renders the sentence.

## The policies neuron

`IPolicies` is the contract of the neuron at `{brain}/policies/default`. Its types are in the namespace `DigitalBrain.Limits`.

- `Propose(rule)` asks the person to confirm the rule. The result is a `ProposalOutcome` with a `ProposalStatus`: `Pending`, `Adopted`, `Denied` or `Refused`.
- `Allow(action, amount, facts)` checks every adopted rule that matches and reserves the amount. It returns a `PolicyDecision`.
- `Release(decisionId)` gives the reservation back when the external action failed.
- `Retire(ruleId)` removes a rule and its reservations.
- `List()` returns the adopted rules. `Actions()` returns the declared actions.

`Propose` and `Retire` refuse an app caller with `UnauthorizedAccessException`: promises are the person's. An action with no matching rule is allowed.

## Enforcing a decision

`PolicyGuard.Require(decision)` throws `RuleViolationException` when the decision is a refusal.
`policies.Guard(action, amount, facts, call, ct)` does the whole sequence: `Allow`, run the call, `Release` if the call throws.

## Signals

The neuron publishes `PolicyProposed`, `PolicyAdopted`, `PolicyRefused` and `PolicyRetired`.

Source: `framework/src/DigitalBrain/Policies`.

## The caller

Every call carries one `Caller`: an `Actor` plus brain, conversation, via and inside. Code reads it from `Context.Caller` or `ICallerAmbient`. Only `EdgeAuthority` factories build one, and the kernel is entered only through `EdgeAuthority.EnterKernel`. A call with no caller is refused on every host. Reminders, timers and activations, and their deferred work, run as `Actor.Scheduler` of the brain. A reaction runs as the caller that carried the delivery when it is of the brain, and as `Actor.Scheduler` otherwise, so `Context.Caller` is set in all neuron code a runtime runs. Inside a neuron the rule is one helper on `Neuron`: `RequireCaller()` and `RequireSameBrain()` refuse a missing caller.

The caller also carries what the human behind it is to its brain, and how they are acting. `Standing` (`None`, `Owner`, `Member`, `Guest`, `Foreign`) is proven at the edge from the membership the edge reads (`BrainRouteGroups.StandingOf`, entered by `BrainRouteGroups.Stood`), recomputed at every edge and never read from a request, a sandbox or a relay; every other mint starts at `None`, and the kernel, the scheduler and modules always stand at `None`. `Agency` is `Direct`, `OwnerSurface`, `Delegated`, `App` or `Platform`: each hop keeps it only through a neuron that declares `[OwnerSurface]`, and through any other neuron a present person becomes `Delegated`. Both ride the cluster's own call context between grains, and the edge filter resets them on any call no edge of the process verified (a cluster client's person becomes `Delegated`, never `Direct`). `Caller.IsOwnerPresent` is a present human (`Caller.HumanPresent`) whose standing is `Owner` and whose agency is `Direct` or `OwnerSurface`; `Caller.IsOwnerAct(act)` is meant to also admit a declared `[OwnerDelegate]` that lists the act and was started by an owner-present act, but that arm is not reachable yet: `EdgeAuthority.OnBehalfOf` with the delegate's type mints the delegate with no standing and no owner-present origin, so a delegate is never an owner act today. `Caller.IsPersonInPerson(brain)` is the stricter rule every person-only gate reads (confirmation answers, storage and folder changes, slot bindings, voice, attachments, devices, vault writes, brain creation and membership changes): a signed-in person, not under an app principal, whose agency is `Direct`, calling outside any model conversation, acting in the brain the gate guards; a present owner through an owner surface or an edge app is not the person in person, and neither is a person of another brain (`EdgeAuthority.VerifiedRemotePerson` mints a delegated agency). It says nothing about standing: the owner-only gates (local folder roots, device enrolment and install, the MCP confirmation skip, app principals) also read `Caller.IsOwnerPresent`. A call that arrives inside the cluster with no sending neuron, and a signal reaction, are never `Direct`. Outside those owner-only gates the owner predicates run in shadow mode: the existing owner checks still decide, and `AuthorityShadow` logs every disagreement at debug and counts it on the `DigitalBrain.Access.Authority` meter, which the service defaults export.
