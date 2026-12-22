<p align="center">
  <img src="docs/assets/ic-mark.svg" alt="IntoChat" width="68" height="68" />
</p>
<h1 align="center">IntoChat</h1>
<h3 align="center">
  All the software you need — brought right into chat.
</h3>
<p align="center">
  A free, private personal AI assistant for <strong>Windows, macOS, and Linux</strong> that remembers your work, reuses the AI subscriptions you already pay for, opens built-in creative &amp; office tools with zero setup, and builds the native apps you are missing.
</p>

<p align="center">
  <a href="https://github.com/intochat/intochat/actions/workflows/ci.yaml"><img src="https://github.com/intochat/intochat/actions/workflows/ci.yaml/badge.svg" alt="CI" /></a>
  <a href="LICENSE"><img src="https://img.shields.io/github/license/intochat/intochat" alt="MIT License" /></a>
  <a href="https://github.com/intochat/intochat/releases/latest"><img src="https://img.shields.io/badge/Desktop-Windows_%C2%B7_macOS_%C2%B7_Linux-0EA5E9" alt="Desktop Platforms" /></a>
</p>

<p align="center">
  <a href="#quick-start"><strong>🚀 Quick Start</strong></a> &nbsp;·&nbsp;
  <a href="#built-in-software--experiences"><strong>🧰 Built-In Tools</strong></a> &nbsp;·&nbsp;
  <a href="#golive-vs-coming-next"><strong>🗺️ Roadmap</strong></a> &nbsp;·&nbsp;
  <a href="docs/index.md"><strong>📖 Docs</strong></a> &nbsp;·&nbsp;
  <a href="CONTRIBUTING.md"><strong>🤖 Contributors &amp; Agents</strong></a>
</p>

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/assets/intochat-hero-dark.svg" />
    <source media="(prefers-color-scheme: light)" srcset="docs/assets/intochat-hero-light.svg" />
    <img src="docs/assets/intochat-hero-dark.svg" alt="IntoChat — Private Memory, Existing AI Subscriptions, and Built-In Tools" width="100%" />
  </picture>
</p>

---

## Why IntoChat?

Most people juggle ten disconnected subscriptions and re-explain their files, meetings, and code to a blank chat box every morning. **IntoChat** puts a private personal AI assistant (**Ino**) and your everyday software in one desktop app—just ask in chat and it works:

- **Bring the AI You Already Have (`$0` Extra Markup)**: Connect your existing **Claude**, **Codex**, **Antigravity**, or **OpenRouter** subscription, or run **100% offline** with local **Ollama** models.
- **Permanent Private Memory on Your Device**: Meetings, call transcripts, spreadsheets, documents, and decisions are linked in an embedded local knowledge graph (`RelateDB`) stored directly on your machine (`~/.intochat`)—so Ino remembers who decided what months ago without leaking your data.
- **Install Complete Experiences, Not Just Prompts**: Instead of wiring MCP servers and dotfiles by hand, install an entire **Experience** in one click. Installing **Software Engineering** automatically provisions **[Passenger IDE](https://github.com/Zaneris/passenger)** over MCP alongside multi-hour autonomous coding, testing, and review workflows.
- **Missing a Tool? Ask IntoChat to Build One**: Need a custom *Budget Manager* or *Invoice Tracker*? Ask Ino in plain English—IntoChat synthesizes, tests, and runs a native app inside your workspace connected directly to your files and memory.

---

## Built-In Software &amp; Experiences

No plugins to babysit and no paid suites required—IntoChat bundles open-source **ArtCraft** studios and managed developer tools that Ino operates headless or opens right next to chat:

- **Office &amp; Data**: **GridCraft** (*Excel-compatible `.xlsx` / `.csv` spreadsheets &amp; pivots*), **WordCraft** (*Word-compatible `.docx` documents*), **DeckCraft** (*PowerPoint-compatible `.pptx` slide decks*), and **PdfCraft** (*`.pdf` editing &amp; OCR*).
- **Design, Photo &amp; Video**: **FigCraft** (*Figma-compatible `.fig` / `.svg` UI design*), **PhotoCraft** (*Photoshop-compatible `.psd` / layered image editing*), **FilmCraft** (*Premiere-compatible `.mp4` non-linear video editing*), plus **VectorCraft**, **EffectCraft**, **SoundCraft**, **CADCraft**, and **SolidCraft**.
- **Software Engineering (`Passenger IDE` Included)**: On-demand **[Passenger IDE](https://github.com/Zaneris/passenger)** (`Passenger --mcp`) pre-wired for semantic symbol search, usages, diagnostics, refactoring, builds, tests, and DevContainer execution.

---

## Free Locally. Pay Only for Cloud Sync.

- **100% Free &amp; Private on Your Device**: The desktop app, local memory graph, agent orchestration, built-in studios, and your own AI connections are free and local-first under the MIT license.
- **Optional IntoChat Cloud**: You only pay if you want **end-to-end encrypted Memory Sync &amp; Replication** across your desktop, laptop, and phone (plus optional hosted team memory and cloud voice/compute).

---

## GoLive vs. Coming Next

| Available Now (GoLive — Developer Preview) | Rolling Out Next (Post-GoLive) |
| :--- | :--- |
| ✅ **Reuse Your AI**: Claude, Codex, Antigravity, OpenRouter &amp; local Ollama | 🔜 **Encrypted Cloud Memory Sync** across Desktop &amp; Mobile |
| ✅ **Multi-Hour Orchestration**: Autonomous planning, sub-agents &amp; verification | 🔜 **Shared Team Memory** &amp; collaborative spaces |
| ✅ **Private On-Device Memory**: Local `RelateDB` graph (`~/.intochat`) | 🔜 **Live Voice-to-Voice Assistant** &amp; real-time call copilot |
| ✅ **Experiences &amp; Skills**: Auto-triggered workflows + **Passenger IDE** MCP | 🔜 **Autonomous Computer Use** &amp; browser task automation |
| ✅ **Clean Core Workspace**: Focused **IntoChat** portal + **Settings** window &amp; preview studios | 🔜 **1-Click Consumer App Builder** &amp; full offline studio sync |

---

## Quick Start

Requires the **.NET 11 Preview SDK** pinned in [`global.json`](global.json) (plus optional [Ollama](https://ollama.com) for local models and [Flutter 3.x](https://flutter.dev) if building the native desktop UI from source):

```bash
git clone https://github.com/intochat/intochat.git
cd intochat

dotnet run intochat.cs preflight   # Check SDK, ports, tools, and local model readiness
dotnet run intochat.cs local       # Launch IntoChat locally (http://localhost:5080)
dotnet run intochat.cs             # Or launch with the native Flutter desktop window
```

Want to inspect the embedded `RelateDB` memory graph in 5 seconds with zero setup? Run `dotnet run examples/relate/inspect-demo.cs`.

---

## Under the Hood &amp; Contributing

Under the simple chat interface, IntoChat runs on **`DigitalBrain`** (`framework/`)—a zero-dependency reactive engine of **Neurons, Synapses, and Signals** that lets **Ino** compose, verify, and learn from native apps and domain experiences (`IntoChat.OS` in `src/`), and even boot bare-metal on dedicated local AI appliances.

- **Human Engineers &amp; Autonomous Coding Agents**: Read **[`CONTRIBUTING.md`](CONTRIBUTING.md)** for the complete repository map, `DigitalBrain` vs. `IntoChat.OS` architecture rules, **Passenger IDE MCP** workflow, analyzer laws (`DB0003`–`DB0064`), and build/test commands.
- **License**: [MIT](LICENSE).
