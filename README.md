<p align="center">
  <img src="docs/assets/ic-mark.svg" alt="IntoChat OS" width="80" height="80" />
</p>
<h1 align="center">IntoChat OS</h1>
<p align="center">
  <strong>Your personal AI operating system.</strong><br />
  Turn 450+ hours of meetings into connected AI memory: Relate links people, topics &amp; decisions across 1,075+ calls so you can talk to your entire work history voice-to-voice.
</p>
<p align="center">
  <a href="https://github.com/intochat/intochat/actions/workflows/ci.yaml"><img src="https://github.com/intochat/intochat/actions/workflows/ci.yaml/badge.svg" alt="CI" /></a>
  <a href="LICENSE"><img src="https://img.shields.io/github/license/intochat/intochat" alt="License" /></a>
  <a href="https://github.com/intochat/intochat/releases/latest"><img src="https://img.shields.io/github/v/release/intochat/intochat" alt="Release" /></a>
  <img src="https://img.shields.io/badge/.NET-11_Preview-512BD4" alt=".NET 11" />
  <img src="https://img.shields.io/badge/Flutter-3.x-02569B" alt="Flutter" />
</p>

<p align="center">
  <a href="https://cloud.intochat.io"><strong>🚀 Try Live in Browser</strong></a> &nbsp;·&nbsp;
  <a href="https://youtu.be/2J8rjVUrliU"><strong>🎬 2-Min Relate Demo Video</strong></a> &nbsp;·&nbsp;
  <a href="https://os.test.intochat.io/download"><strong>⬇️ Download Hub</strong></a> &nbsp;·&nbsp;
  <a href="docs/self-hosting.md"><strong>🐳 Self-Host &amp; Aspire</strong></a>
</p>

<p align="center">
  <img src="docs/assets/relate-memory-flow.svg" alt="IntoChat OS x RelateDB Connected Memory Architecture" width="100%" />
</p>

---

## Try in 1 Click, Own Forever

Launch instantly at **[os.test.intochat.io](https://os.test.intochat.io)** or install the native shell on your device from **[os.test.intochat.io/download](https://os.test.intochat.io/download)**:

| Platform | Direct Download &amp; One-Line Install |
| :--- | :--- |
| 🪟 **Windows (x64)** | [Installer (.exe)](https://github.com/intochat/intochat/releases/latest/download/IntoChat-Setup-win-x64.exe) *(Velopack 1-click installer with automatic delta updates)* · [Portable (.zip)](https://github.com/intochat/intochat/releases/latest/download/intochat-win-x64.zip)<br>`irm https://github.com/intochat/intochat/releases/latest/download/install.ps1 \| iex` |
| 🍎 **macOS (Apple Silicon)** | [Disk Image (.dmg)](https://github.com/intochat/intochat/releases/latest/download/IntoChat-macos-arm64.dmg) · [Installer (.pkg)](https://github.com/intochat/intochat/releases/latest/download/IntoChat-macos-arm64.pkg) · [.tar.gz](https://github.com/intochat/intochat/releases/latest/download/intochat-osx-arm64.tar.gz)<br>`curl -fsSL https://github.com/intochat/intochat/releases/latest/download/install.sh \| sh` |
| 🐧 **Linux (x64)** | [AppImage](https://github.com/intochat/intochat/releases/latest/download/IntoChat-linux-x86_64.AppImage) · [.tar.gz](https://github.com/intochat/intochat/releases/latest/download/intochat-linux-x64.tar.gz) |
| 🤖 **Android** | [APK (.apk)](https://github.com/intochat/intochat/releases/latest/download/intochat-android.apk) |
| 📱 **iOS** | [Unsigned IPA (.ipa)](https://github.com/intochat/intochat/releases/latest/download/intochat-ios-unsigned.ipa) · *Or install as PWA from Safari via Share → Add to Home Screen* |

> Every shell speaks one protocol. On Android and iOS, the shell connects to your local server or cloud brain. Looking to run the container (`ghcr.io/intochat/os`) or compose a `.NET Aspire` AppHost? See [`docs/self-hosting.md`](docs/self-hosting.md).

---

## Why IntoChat OS?

### 1. One Sovereign Brain, Three Ways to Run It
Run an ephemeral brain in **Browser RAM** for an instant trial, sign into a **Cloud Brain** (`into.chat`), or run **100% locally on your machine** (`~/.intochat`, cold start `<1.5s`, TPM/DPAPI sovereign key custody, local [Ollama](https://ollama.com) or cloud models). The shell never changes — only your brain's address does.

### 2. An OS That Writes Its Own Apps
Ask **Ino** for a tool, dashboard, or workflow → Roslyn compiles it, AST-sanitizes it, sandbox-verifies it against live scenarios, and pins an interactive reactive app directly onto your workspace. Credentials stay sealed inside connections; apps never see raw tokens.

### 3. Built on DigitalBrain (`framework/`)
Powered by the open-source [`DigitalBrain`](framework/README.md) framework: event-sourced **Neurons**, **Signals**, **Synapses**, and strict DDD boundary contracts ([core vocabulary](framework/README.md#core-vocabulary)). Modular by construction with zero monolithic lock-in.

---

## Build & Contribute in 60 Seconds

Prerequisites: the .NET SDK pinned in [`global.json`](global.json) (.NET 11 Preview), Docker (Linux containers), and [Ollama](https://ollama.com) on the host for the local profile.

```bash
dotnet run intochat.cs preflight   # verify machine, Docker, Ollama
dotnet run intochat.cs local       # lean local profile
dotnet run intochat.cs             # full stack with Flutter shell
```

Run from the repository root. All profiles and flags are documented at the top of [`intochat.cs`](intochat.cs).

### `1 Folder = 1 Module` Architecture

Adding a new connector or capability requires **zero external configuration edits**:

```bash
dotnet new digitalbrain-module
```

Drop your module folder under `src/Modules/`, implement a `Module` class with `[Module]` and `Manifest`, and compile-time source generation (`[GeneratedModuleRegistry]` / `BuiltInModuleTypes()`, plus `RegisteredModuleAttribute` for external roots) registers it into the OS catalog. Every module's README stays synchronized with its bound options and secrets via `ModuleDocumentationFacts` (`UPDATE_DOCS=1`). Read the full guide in [`docs/modules.md`](docs/modules.md).

### Repository Map

| Layer | Path | What Lives Here |
| :--- | :--- | :--- |
| **Kernel** | [`src/IntoChat.OS.Kernel`](src/IntoChat.OS.Kernel), [`src/IntoChat.OS.Sandbox`](src/IntoChat.OS.Sandbox) | Host process that runs a brain on a machine + isolated Roslyn/sandbox runtime |
| **System Apps** | [`src/IntoChat.OS.Apps`](src/IntoChat.OS.Apps) | Ino, Creator, Desktop, Settings, Tasks, and built-in DigitalBrain apps |
| **Modules** | [`src/Modules`](src/Modules) | 26+ modules: RelateDB (Cypher 25), AI, GitHub, Google, Postgres, Storage, Playwright, MCP, and more |
| **Shell** | [`ui/`](ui) *(Flutter)*, [`src/IntoChat.OS.Desktop`](src/IntoChat.OS.Desktop) *(launcher)* | Cross-platform shell for Desktop, Web, and Mobile |
| **DigitalBrain** | [`framework/`](framework/README.md) | Core runtime, primitives (Neurons, Signals, Synapses), and templates |

---

## Use case

Knowledge workers accumulate hundreds of hours of meetings, voice notes, and chat threads across disconnected tools (in our real-world benchmark: **1,075 Google Calendar meetings** and **794 Plaud AI recordings** / **448.6 hours** of transcripts over six months). Vector search alone retrieves isolated text chunks without understanding **who** attended **which** recurring meeting series, **which** audio transcript belongs to **which** calendar event, **who** owns open action items, or **which** newer decisions supersede older ones.

IntoChat OS embeds **RelateDB** (`Ambystech.Relate`, Cypher 25) per sovereign user brain so your personal AI agent (**Ino**) traverses connected people, meetings, recordings, decisions, action items, and preferences in `<2 ms`—powering both **chat** (e.g., drafting accurate go-live slide decks in one prompt) and **real-time full-duplex voice-to-voice calls** without ever re-explaining your work context.

## How it uses Relate

- **Mode**: `single file` (`RelateDatabase.Open(storePath)` via [`src/Modules/Infrastructure/RelateDb/`](src/Modules/Infrastructure/RelateDb/))
- **Why this mode**: In IntoChat, each user's memory is a portable store that travels: one private `relate.rl` file per user on local disk (`~/.intochat/brains/{brain}/relate.rl`) for complete privacy, with zero sidecar files to manage. Because a single brain process serves both AI recall and our in-process Studio (`/relate/`), single-file mode's single-writer exclusivity fits naturally while making Azure Blob Storage sync (`relate-graphs/{brain}/relate.rl`) a clean single-blob upload.
- **What the graph models**:
  - **Calendar & Voice Archives** ([`CalendarArchiveSource.cs`](src/Modules/AI/Memory/CalendarArchiveSource.cs), [`PlaudArchiveSource.cs`](src/Modules/AI/Memory/PlaudArchiveSource.cs)): `:Calendar`, `:MeetingSeries`, `:Meeting`, `:Recording`, `:Person`, `:Topic`, `:Highlight`, and `:ActionItem`, correlating unlinked voice recordings to calendar events within ±10 minutes via `(:Recording)-[:RECORDING_OF]->(:Meeting)` using batched Cypher 25 `UNWIND ... MERGE` writes.
  - **Live Chat & Voice Episodes** ([`EpisodeMemoryPipeline.cs`](src/Modules/AI/Memory/EpisodeMemoryPipeline.cs), [`CallMemoryIndexer.cs`](src/Modules/AI/Calls/Application/CallMemoryIndexer.cs)): `:Memory`, `:Episode`, `:Decision`, `:ActionItem`, and owner-only `:Preference` nodes recalled before every chat and live voice turn.
  - **Auditable Belief Lineage** ([`MemoryGraphOntology.cs`](src/Modules/AI/Memory/MemoryGraphOntology.cs)): `(curr)-[:SUPERSEDES]->(prev)` edges so active queries filter `WHERE NOT ()-[:SUPERSEDES]->(n)` while keeping historical beliefs auditable, plus a built-in read-only local **RelateDB Studio** (`/relate/`, `EXPLAIN`-classified + transactionally rolled-back reads).

## Setup and run

1. **5-second zero-Docker RelateDB store inspection** *(only .NET 11 SDK from [`global.json`](global.json) required — zero Docker, zero API keys)*:
   ```bash
   git clone https://github.com/intochat/intochat.git
   cd intochat
   dotnet run examples/relate/inspect-demo.cs
   # Or run any custom Cypher 25 query directly against the persistent store:
   dotnet run examples/relate/inspect-demo.cs "MATCH (p:Person)-[:ATTENDED]->(m:Meeting) RETURN p.name, m.title"
   ```
2. **Full IntoChat OS stack prerequisites**: .NET 11 Preview SDK (pinned in [`global.json`](global.json)), Docker (Linux containers, for local Aspire resources), and either **[Ollama](https://ollama.com)** (100% free local inference, no API key required) or your own cloud LLM/voice API key.
3. **Verify & start full OS locally**:
   ```bash
   dotnet run intochat.cs preflight   # verify SDK, Docker, and local Ollama
   dotnet run intochat.cs local       # launch IntoChat OS local profile (or omit 'local' to launch with Flutter desktop shell)
   ```
4. **LLM / Voice provider configuration**:
   - **Zero-key local mode**: Runs out of the box against your local Ollama models (and local `WhisperLargeV3Turbo` / `SherpaOnnx Kokoro-82M` voice).
   - **Cloud LLM & Realtime Voice (optional, judges supply their own key)**: Open **Settings → Connections / AI** in the IntoChat OS UI (locally or at **[cloud.intochat.io](https://cloud.intochat.io)**) and enter your API key for **OpenRouter**, **OpenAI** (`gpt-4.1-mini` for chat / `gpt-realtime` for live full-duplex voice-to-voice calls, as shown in the demo video), or **Anthropic** (`claude-sonnet-4-5`). No real API keys are committed to this repository.
5. **Explore RelateDB Studio & run tests**:
   - Drop a `calendar.sqlite` or `plaud.sqlite` export into chat with Ino, or open **RelateDB Studio** at `/relate/` on your local kernel endpoint to run read-only Cypher 25 queries and explore the live force-directed graph.
   - Run the RelateDB unit & integration test suite directly:
     ```bash
     dotnet test tests/IntoChat.OS.Tests.Unit --filter "FullyQualifiedName~Relate"
     ```

## Where the data lives

- **Inspectable persistent sample store in this repo**: [`examples/relate/demo-memory.rl`](examples/relate/demo-memory.rl) (documented in [`examples/relate/README.md`](examples/relate/README.md) and inspectable via [`examples/relate/inspect-demo.cs`](examples/relate/inspect-demo.cs) — a sanitized single-file RelateDB store populated with the full IntoChat OS Cypher 25 memory ontology).
- **Runtime persistent store per brain**: `~/.intochat/brains/{brainId}/relate.rl` on local runs (managed by [`RelateGraphs.cs`](src/Modules/Infrastructure/RelateDb/RelateGraphs.cs)), checkpointed every 30s when dirty to `relate-graphs/{brainId}/relate.rl` in Blob Storage / Azurite.

---

## Documentation & Community

- **[Contributing Guide](CONTRIBUTING.md)** — PR workflow, architecture ratchets, and build/test commands
- **[Module Authoring Guide](docs/modules.md)** — `1 Folder = 1 Module` model, contracts, options, and secrets
- **[Self-Hosting & .NET Aspire](docs/self-hosting.md)** — Container hosting (`ghcr.io/intochat/os`), Aspire AppHost integration, and packages/distribution matrix
- **[Self-Improving Loop Architecture](docs/self-improving-loop-architecture.html)** — Visual architecture of the live authoring & verification loop
- **[Full Product Docs](docs/index.md)** · **[Framework Docs](framework/docs/README.md)** · **[Changelog](CHANGELOG.md)** · **[Security](SECURITY.md)** · **[License](LICENSE)**
