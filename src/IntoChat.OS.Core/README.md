# IntoChat.OS.Core

One OS Core implementation assembly: the AI, Workspace, Plugins, Roslyn, Identity and Infrastructure bounded contexts, the Aspire, ComputeFabric, Mesh and SystemLifecycle components, and the shipped shell apps. Contract SDK assemblies stay at their frozen paths (D-014).

Bounded context and component documentation:

- `Contexts/AI/README.md` (`ai`), `Contexts/Identity/README.md` (`identity`), `Contexts/Infrastructure/README.md`, `Contexts/Plugins/README.md`, `Contexts/Workspace/README.md` (`apps`)
- `Components/Aspire/README.md`, `Components/ComputeFabric/README.md`, `Components/SystemLifecycle/README.md`
- `Features/CreativeStudio/README.md`, `Features/Markdraw/README.md`, `Features/SoftwareEngineering/README.md`

How to test: `tests/IntoChat.OS.Tests.Unit`, `tests/IntoChat.OS.Tests.Integration`, and `tests/IntoChat.OS.Architecture.Tests.Unit`.

Documentation: `docs/modules.md` at the repository root.
