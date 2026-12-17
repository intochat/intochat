<p align="center">
  <img src="docs/assets/ic-mark.svg" alt="IntoChat" width="76" height="76" />
</p>
<h1 align="center">IntoChat — AI-Native Operating System</h1>
<h3 align="center">
  Turn 450+ hours of meetings into connected AI memory: Relate links people, topics &amp; decisions across 1,075+ calls so you can talk to your entire work history voice-to-voice.
</h3>

<p align="center">
  <a href="https://youtu.be/2J8rjVUrliU"><strong>🎬 Watch 2-Min Demo Video</strong></a> &nbsp;·&nbsp;
  <a href="https://devpost.com/software/intochat"><strong>🏆 Devpost Submission</strong></a> &nbsp;·&nbsp;
  <a href="docs/index.md"><strong>📖 Documentation</strong></a> &nbsp;·&nbsp;
  <a href="mailto:vlad@intochat.io"><strong>✉️ Request Cloud Invite</strong></a>
</p>

<p align="center">
  <a href="https://github.com/intochat/intochat/actions/workflows/ci.yaml"><img src="https://github.com/intochat/intochat/actions/workflows/ci.yaml/badge.svg" alt="CI" /></a>
  <a href="LICENSE"><img src="https://img.shields.io/github/license/intochat/intochat" alt="License" /></a>
  <img src="https://img.shields.io/badge/RelateDB-Cypher_25-0EA5E9" alt="RelateDB Cypher 25" />
  <img src="https://img.shields.io/badge/.NET-11_Preview-512BD4" alt=".NET 11" />
  <img src="https://img.shields.io/badge/Flutter-3.x-02569B" alt="Flutter" />
</p>

<p align="center">
  <img src="docs/assets/relate-memory-flow.svg" alt="IntoChat x RelateDB Connected Voice-to-Voice Memory Architecture" width="100%" />
</p>

<table>
  <tr>
    <td align="center" width="33%">
      <a href="docs/assets/relate-sqlite-import.png"><img src="docs/assets/relate-sqlite-import.png" alt="Drop-in Calendar &amp; Plaud SQLite Import" /></a><br />
      <sub><strong>1 · Drop-In SQLite Sync</strong><br />1,075 Calendar meetings + 794 Plaud recordings</sub>
    </td>
    <td align="center" width="33%">
      <a href="docs/assets/relate-studio-counts.png"><img src="docs/assets/relate-studio-counts.png" alt="Built-in RelateDB Studio (Cypher 25)" /></a><br />
      <sub><strong>2 · RelateDB Studio (<code>/relate/</code>)</strong><br />7,232 topics &amp; 5,416 action items in &lt;2 ms</sub>
    </td>
    <td align="center" width="33%">
      <a href="docs/assets/relate-voice-recall.png"><img src="docs/assets/relate-voice-recall.png" alt="Live Voice-to-Voice Call with Connected Memory" /></a><br />
      <sub><strong>3 · Voice-to-Voice Recall</strong><br />Talk live to Ino across 6 months of work</sub>
    </td>
  </tr>
</table>

---

## Use case

Knowledge workers drown in scattered meeting history. Over six months at an enterprise company, our teammate accumulated **1,075 Google Calendar meetings** and **794 wearable AI voice recordings (Plaud)**—totaling **448.6 hours of calls** and **90,319 speaker turns**. Standard vector search only retrieves isolated text snippets; it loses **who** attended **which** recurring meeting series, **which** standalone audio transcript belongs to **which** calendar invite, **who** owns open action items, and **which** newer decisions replaced older ones.

IntoChat solves both past and future workplace memory in one private workspace:
- **Backfill months of history**: Drop **Google Calendar (`calendar.sqlite`)** and **AI voice recorder (`plaud.sqlite`)** exports straight into chat to connect meetings, speakers, topics, highlights, and action items automatically.
- **Replace ephemeral video calls**: Run ongoing **1:1 and group calls directly inside IntoChat** (instead of losing context after hanging up on Google Meet), with live transcription indexed straight into your permanent Relate graph.
- **Talk to your memory voice-to-voice (locally or with your own API key)**: Call **Ino** (your personal AI agent) and ask open-ended questions or draft go-live presentations in one prompt—without ever re-explaining your work.

---

## How it uses Relate

- **Mode**: `single file` (`RelateDatabase.Open(storePath)` via [`src/Modules/Infrastructure/RelateDb/`](src/Modules/Infrastructure/RelateDb/))
- **Why this mode**: In IntoChat, each user's memory is a portable store that travels: one private `relate.rl` file per user on local disk (`~/.intochat/brains/{brain}/relate.rl`) for complete privacy, with zero sidecar files to manage. Because a single brain process serves both AI recall and our in-process Studio (`/relate/`), single-file mode's single-writer exclusivity fits naturally while making Azure Blob Storage sync (`relate-graphs/{brain}/relate.rl`) a clean single-blob upload.
- **What the graph models**:

| RelateDB Relationship | What Connects to What &amp; Why It Matters |
| :--- | :--- |
| `(:Recording)-[:RECORDING_OF]->(:Meeting)` | Temporally matches standalone voice recordings to Google Calendar meetings within a ±10-minute window ([`PlaudArchiveSource.cs`](src/Modules/AI/Memory/PlaudArchiveSource.cs)). |
| `(:Meeting)-[:INSTANCE_OF]->(:MeetingSeries)` &amp; `[:IN_CALENDAR]->(:Calendar)` | Links daily standups and workshops across multi-month project tracks ([`CalendarArchiveSource.cs`](src/Modules/AI/Memory/CalendarArchiveSource.cs)). |
| `(:Person)-[:ORGANIZED\|ATTENDED]->(:Meeting)` &amp; `[:SPOKE_IN]->(:Recording)` | Unifies calendar invitees (`117+` emails) with diarized voice speakers (`267` `:Person` nodes). |
| `(:Recording)-[:COVERS_TOPIC]->(:Topic)` &amp; `[:HAS_HIGHLIGHT]->(:Highlight)` | Connects `7,232+` topics across calls so recurring initiatives surface in `&lt;2 ms`. |
| `(:Recording\|:Episode)-[:PRODUCED_ACTION]->(:ActionItem)-[:ASSIGNED_TO]->(:Person)` | Tracks `5,416+` attributed action items and `(:Episode)-[:PRODUCED_DECISION]->(:Decision)` call outcomes ([`EpisodeMemoryPipeline.cs`](src/Modules/AI/Memory/EpisodeMemoryPipeline.cs)). |
| `(curr:Preference)-[:SUPERSEDES]->(prev:Preference)` | Preserves auditable belief lineage while active Cypher 25 recall filters `WHERE NOT ()-[:SUPERSEDES]->(p)` ([`MemoryGraphOntology.cs`](src/Modules/AI/Memory/MemoryGraphOntology.cs)). |

---

## Setup and run

### Option A — Inspect the Relate graph in 5 seconds *(No Docker, No GPU, No API Keys)*

Requires only the **.NET 11 Preview SDK** pinned in [`global.json`](global.json). Opens the persistent sample store [`examples/relate/demo-memory.rl`](examples/relate/demo-memory.rl) in-process and runs Cypher 25 queries over its nodes, connected meetings/recordings, and `[:SUPERSEDES]` lineage:

```bash
git clone https://github.com/intochat/intochat.git
cd intochat
dotnet run examples/relate/inspect-demo.cs

# Or run any custom Cypher 25 query directly against demo-memory.rl:
dotnet run examples/relate/inspect-demo.cs "MATCH (p:Person)-[:ATTENDED]->(m:Meeting) RETURN p.name, m.title"
```

You can also run the RelateDB unit test suite (including `EXPLAIN` + transactional read-rollback Studio guardrails):

```bash
dotnet test tests/IntoChat.OS.Tests.Unit --filter "FullyQualifiedName~Relate"
```

### Option B — Run Full IntoChat OS Locally *(100% Local AI &amp; Voice, or Use Your Own API Key)*

**Prerequisites**:
1. **.NET 11 Preview SDK** (pinned in [`global.json`](global.json))
2. **Docker** (running Linux containers, orchestrated automatically by **.NET Aspire**)
3. **[Ollama](https://ollama.com)** on the host machine (for zero-key local LLM &amp; embeddings)
4. **Flutter 3.x SDK** *(optional — needed only if launching the native desktop shell; `local` also serves the web UI on `http://localhost:5080`)*

```bash
dotnet run intochat.cs preflight   # verify .NET, Docker, ports, GPU, and Ollama
dotnet run intochat.cs local       # start local Aspire stack + pull default Ollama model if missing
dotnet run intochat.cs             # or start full stack with native Flutter desktop shell
```

Once running, open `http://localhost:5080` (and `/relate/` on the local kernel endpoint for the interactive **RelateDB Studio** Cypher 25 graph explorer).

> [!NOTE]
> **Local Voice-to-Voice &amp; Compute Power**: IntoChat runs **100% locally** out of the box—including local voice-to-voice calls with Ino via on-device speech recognition (`WhisperLargeV3Turbo`), voice activity detection (`Silero VAD`), local `Ollama`, and neural TTS (`SherpaOnnx Kokoro-82M`). Real-time local voice latency depends on your machine's CPU/GPU compute power; on lightweight laptops, you can **Use Your Own API Key** in **Settings → Connections / AI** for **OpenRouter**, **OpenAI** (`gpt-4.1-mini` for chat / `gpt-realtime` for low-latency live voice calls), or **Anthropic** (`claude-sonnet-4-5`). No API keys are committed to this repository.
>
> **Hosted Cloud Access (Invite-Only)**: IntoChat is designed local-first, and public self-registration on **[cloud.intochat.io](https://cloud.intochat.io)** is closed to prevent public cloud abuse. If you are a hackathon judge or want early hosted access without running Docker locally, email **[vlad@intochat.io](mailto:vlad@intochat.io)** for an instant invite (and connect your own API key in Settings).

---

## Where the data lives

- **Inspectable persistent sample store in this repo**: [`examples/relate/demo-memory.rl`](examples/relate/demo-memory.rl) (documented in [`examples/relate/README.md`](examples/relate/README.md) and queried by [`examples/relate/inspect-demo.cs`](examples/relate/inspect-demo.cs)).
- **Runtime persistent store per user brain**: `~/.intochat/brains/{brainId}/relate.rl` on local runs (managed by [`RelateGraphs.cs`](src/IntoChat.OS.Core/Contexts/Infrastructure/RelateDb/RelateGraphs.cs)), checkpointed automatically when dirty to `relate-graphs/{brainId}/relate.rl` in Azure Blob Storage / Azurite.

---

## Repository Map &amp; Documentation

| Layer | Path | What Lives Here |
| :--- | :--- | :--- |
| **RelateDB Engine &amp; Studio** | [`src/IntoChat.OS.Core/Contexts/Infrastructure/RelateDb`](src/IntoChat.OS.Core/Contexts/Infrastructure/RelateDb) | Embedded `Ambystech.Relate` Cypher 25 store, read-rollback guardrails, Blob sync &amp; `/relate/` Studio |
| **Connected Memory &amp; Voice** | [`src/IntoChat.OS.Core/Contexts/AI/Memory`](src/IntoChat.OS.Core/Contexts/AI/Memory), [`src/IntoChat.OS.Core/Contexts/AI/Calls`](src/IntoChat.OS.Core/Contexts/AI/Calls) | Calendar &amp; Plaud SQLite importers, `MemoryGraphOntology`, live call indexer &amp; voice-to-voice turn recall |
| **Kernel &amp; Aspire Host** | [`src/IntoChat.OS.Kernel`](src/IntoChat.OS.Kernel), [`src/IntoChat.OS.AppHost`](src/IntoChat.OS.AppHost) | Sovereign brain host, isolated Roslyn app sandbox, and `.NET Aspire` orchestration |
| **Cross-Platform Shell** | [`ui/`](ui), [`src/IntoChat.OS.Apps`](src/IntoChat.OS.Apps) | Flutter desktop/web/mobile shell and built-in Ino, Creator, Settings &amp; Tasks apps |
| **DigitalBrain Framework** | [`framework/`](framework/README.md) | Event-sourced Neurons, Signals, Synapses &amp; `1 Folder = 1 Module` runtime |

- **[Getting Started](docs/getting-started.md)** · **[Security Architecture](ARCHITECTURE-SECURITY.md)** · **[Ino, Memory &amp; Voice](docs/ino-and-memory.md)** · **[Self-Hosting &amp; Aspire](docs/self-hosting.md)** · **[Module Guide](docs/modules.md)** · **[Releases](https://github.com/intochat/intochat/releases/latest)** · **[Contributing](CONTRIBUTING.md)** · **[License](LICENSE)**
