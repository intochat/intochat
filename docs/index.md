# IntoChat

IntoChat is a personal AI operating system.

You have a brain: one person's or team's workspace, with its data, apps and connections. An agent called Ino does work for you in that brain. You choose where the brain runs.

## Pages

- [Getting started](getting-started.md): run the product from a clone.
- [Concepts](concepts.md): brain, where it runs, connection, capability, friends and groups, app, Ino.
- [Architecture](architecture.md): how the parts fit together.
- [Modules](modules.md): connectors and capabilities.
- [Ino and memory](ino-and-memory.md): the agent and what it remembers.
- [Calls](calls.md): LiveKit rooms, live speaker-attributed transcription, and the assistant in a group.
- [Sandbox and live behaviors](sandbox-and-live-behaviors.md): how apps made at runtime are run.
- [Self-hosting and .NET Aspire](self-hosting.md): container hosting, Aspire AppHost integration, and package distribution.
- [Deployment and Pulumi IaC](deployment.md): universal environment deployment, sandbox modes, and Pulumi synthesis.
- [Native AOT readiness](native-aot-readiness.md): Native AOT compilation, Roslyn DevKit boundary, and desktop packaging.
- [Latest technical implementation (v1.0)](latest-technical-implementation.md): as-built reference for closed-loop `@Ino` triage, Day-0 `FreeWebSearch` (`SearXNG`), baked-in `hanzhad` toolchain (`pin-vault`, `agent-devcontainers-orchestrator`, `self-hosted-ci-runners`), macOS installer, `IntoChat Cloud` VFS, Spaces, and 16 standalone ArtCraft windows.

## The framework

IntoChat is built on DigitalBrain, which lives in `framework/` in this repository. DigitalBrain defines the vocabulary: neuron, signal, synapse, app, module. These pages use those words and do not explain them again. Read the [framework documentation](../framework/docs/README.md) first if they are new to you.

## The four parts

| Part | What it is | Where |
|---|---|---|
| Kernel | The host process that runs a brain on a machine | `src/IntoChat.OS.Kernel`, `src/IntoChat.OS.Sandbox` |
| System apps | Settings, Tasks, Creator, Gallery and the rest | `src/IntoChat.OS.Core/Features` |
| Modules | Connectors and capabilities | `src/Modules` |
| Shell | What the person sees | `ui` (Flutter), `intochat.cs` (launcher) |

## Contributing

See [CONTRIBUTING.md](../CONTRIBUTING.md) at the repository root.
