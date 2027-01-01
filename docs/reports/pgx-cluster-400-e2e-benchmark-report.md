# IntoChat + 2x Lenovo ThinkStation PGX Cluster — Native IntoChat OS Delivery & Verification Report

> **Architecture:** Pure `.NET 11` / IntoChat OS (`Nvidia.Software.Spark`) deployed natively (`linux-arm64`, `-p:IntoChatOSProductionOnly=true`) onto `pgx-1:8000` (`intochat-spark-kernel.service`) — **zero Python gateway/shim files (`deploy/pgx/` deleted locally and on PGX)**
> **PGX Cluster State:** `http://192.168.50.38:8000/v1` · `2x PGX Spark · 211/243 GiB UMA · 4/4 ready` (`231/243 GiB` with on-demand `Muse` resident)
> **Live Execution:** Verified across direct PGX cluster benchmarks, macOS standalone `dotnet intochat.cs` (cold UDP discovery + visual UI check), and live `dotnet intochat.cs --dev` via Antigravity MCP + `/ai/talk` PersonaPlex voice round-trip

---

## 1. Executive Summary & Architectural Shift (Option B Delivered)

| Dimension | Legacy Pre-Refactor State | Option B Native IntoChat OS State |
| :--- | :--- | :--- |
| **PGX Edge Service** | Python FastAPI gateway + Python FLUX shim (`deploy/pgx/`) | Native C# `IntoChat.Kernel` (`Nvidia.Software.Spark`) systemd service (`~235.3 MiB` RSS, `0B` swap, `ZERO_PYTHON_PROCESSES`) |
| **vLLM Collective & Flags** | `EP=2` / `PYNCCL` + `MTP=2` (`0/358` acceptance) | `B12X_ROCENANTE` `TP=2` + `VLLM_ENABLE_ROCE_ALLREDUCE=1` (`rocep1s0f1,roceP2p1s0f1`), `-MTP`, `--kv-cache-dtype fp8`, `--block-size 256` |
| **DeepSeek-V4-Flash Single Stream** | `18.32–19.29 tok/s` | **`27.61 tok/s`** (`+43%..+51%`, `300.2 ms` TTFT, `1,188` reasoning chars via `delta.reasoning`) |
| **DeepSeek-V4-Flash Batch (`C=4`)** | `32.77 tok/s` aggregate | **`72.95 tok/s`** aggregate (`+123%`, `18.28 tok/s` mean) · `C=2`: **`45.98 tok/s`** (`23.01 tok/s` mean) |
| **Muse Glimmer 1.5 Uncensored** | `3.26 tok/s` (swap-thrashing) | **`12.38–12.60 tok/s` decode** (`11.83 tok/s` warm wall, `563 ms` warm TTFT) on-demand on `pgx-1` |
| **FLUX.1-schnell (`512x512`, `4` steps)** | CUDA OOM on `pgx-2` | **`HTTP 200` valid PNG (`397,259 B`) in `55.5–57.0s`** on `pgx-1` (`sd-cli`) while DeepSeek + PersonaPlex stay resident |
| **PersonaPlex-7B Voice WS** | Python WebSocket shim | Pure-C# `Concentus` RFC-3533 `OggOpusDemuxer` (`ws://192.168.50.38:8000/v1/voice/ws`) + live `/ai/talk` round-trip |
| **macOS Cold Discovery** | Required `--dev` or manual endpoint entry | Cold `dotnet intochat.cs` discovered PGX over UDP `41234` and auto-populated `~/.intochat/spark-cluster.json` |

### Key Implementation Highlights (`software/nvidia/spark` & `eng/spark`)
- **Zero-Python Software (`software/nvidia/spark/`):** Implemented `NvidiaSparkSoftware`, `NvidiaSparkClusterService`, `NvidiaSparkEndpoints`, `NvidiaSparkDiscoveryResponder`, `NvidiaSparkPersonaPlexBridge`, `NvidiaSparkMetrics`, `NvidiaSparkAccelerator`, and `NvidiaSparkJsonContext` with Native AOT (`0` first-party `IL` warnings) and architecture ratchet coverage in `tests/IntoChat.Architecture.Tests.Unit/AiSupplyChainAndLicenseRatchetFacts.cs`.
- **Non-Blocking Ogg/Opus Bridge:** Fixed `NvidiaSparkPersonaPlexBridge.cs` to flush initial Ogg/Opus BOS + OpusTags pages from offset `0` and replaced blocking `OpusOggReadStream` (`CanSeek == false` spin bug) with a non-blocking RFC-3533 `OggOpusDemuxer` + direct `Concentus` `IOpusDecoder.Decode`.
- **Clean On-Demand & Cross-Node Coexistence:** `pgx-1` runs `intochat-spark-kernel.service` (`:8000`), `pgx-vllm-head` (`:8001`), on-demand `llamacpp-muse`, and local `sd-cli` (stopping idle `pgx-muse-uncensored` before FLUX); `pgx-2` runs `pgx-vllm-worker` and `pgx-personaplex.service` (`:8998`).

---

## 2. PGX Cluster Direct Performance & Node Telemetry

### 2.1 Direct PGX Cluster Benchmarks (`http://192.168.50.38:8000`)

| Benchmark Case | Model | Result | Measured Metrics |
| :--- | :--- | :---: | :--- |
| Warmup Chat | `deepseek-v4-flash` | PASS | `1,331 ms` wall, `585 ms` TTFT |
| Single-Stream Decode | `deepseek-v4-flash` | PASS | **`27.61 tok/s`** (`300` tokens, `10,866 ms` wall, `300.2 ms` TTFT, `reasonChars=1,188`) |
| Native Tool Calling | `deepseek-v4-flash` | PASS | `3,223 ms` wall, `823.6 ms` TTFT, `finish=tool_calls` (`4` tool calls) |
| Concurrent Batch `C=2` | `deepseek-v4-flash` | PASS | **`45.98 tok/s` aggregate** (`23.01 tok/s` mean per stream) |
| Concurrent Batch `C=4` | `deepseek-v4-flash` | PASS | **`72.95 tok/s` aggregate** (`18.28 tok/s` mean per stream) |
| Uncensored Cold + Decode | `muse-glimmer-1.5-uncensored` | PASS | `86,771 ms` cold wall (`79,149 ms` cold container spin-up, **`12.60 tok/s` gen**) |
| Uncensored Warm Decode | `muse-glimmer-1.5-uncensored` | PASS | `12,683 ms` wall (`563 ms` TTFT, **`12.38 tok/s` gen**, `11.83 tok/s` wall) |
| Concurrent Image Gen | `flux-schnell` (`512x512`, `4` steps) | PASS | `HTTP 200` valid PNG in `57s` while DeepSeek + PersonaPlex stayed resident (`0` OOM) |
| Direct Voice WS (`Concentus`) | `personaplex-7b` | PASS | `gotReady=True`, `188,160 B` (`3.92s` @ 24 kHz PCM16) + text `" Hi Yes, hi there"` |
| LAN Discovery Responder | UDP `:41234` | PASS | Responded live as `intochat-pgx-spark` |

### 2.2 Live Node Memory Snapshot (`/cluster/health` & `free -h`)

| Node | `/cluster/health` Reported UMA | `free -h` Total / Used / Available | Swap Used | Active Services |
| :--- | :--- | :--- | :--- | :--- |
| `pgx-1` (`192.168.50.38`) | `95.9 / 121.7 GiB` (`25.8 GiB` free) | `121 GiB` / `95 GiB` / `25 GiB` | `5.5 GiB` | `intochat-spark-kernel` (`:8000`), `pgx-vllm-head` (`:8001`), on-demand `llamacpp-muse`, `sd-cli` |
| `pgx-2` (`192.168.100.2`) | `115.2 / 121.7 GiB` (`6.5 GiB` free) | `121 GiB` / `115 GiB` / `6.4 GiB` | `4.2 GiB` | `pgx-vllm-worker`, `pgx-personaplex` (`:8998`) |
| **Cluster Summary** | **`211 / 243 GiB` UMA · `4/4 ready`** | — | `9.76 GiB` | `ZERO_PYTHON_PROCESSES` confirmed via `ps aux` |

---

## 3. Standalone macOS Verification (`dotnet intochat.cs`)

| Verification Check | Observed Result |
| :--- | :--- |
| Cold UDP Discovery (`~/.intochat/spark-cluster.json` deleted beforehand) | Auto-discovered `http://192.168.50.38:8000/v1` and `ws://192.168.50.38:8000/v1/voice/ws` without `--dev` |
| Router Model Mapping (`/brains/owner/mcp`) | `IntoChat Auto` -> `DeepSeek V4 Flash`, `IntoChat Fast` -> `DeepSeek V4 Flash` (`bge-m3` excluded from chat routes) |
| Engine Backing Setting | `ai/segmented:intochat-engine-backing = spark` |
| Live Visual Screenshot Inspection (`standalone_model_picker.png`) | Single-chrome Model Picker popover intact; `2x PGX Spark · 231/243...` + Ollama `2 local model(s)` (zero `bge-m3`); macOS `⌥Space` badge intact |

---

## 4. Live `--dev` (`dotnet intochat.cs --dev`) + Antigravity MCP + `/ai/talk` Results

### 4.1 Gateway `/cluster/metrics` During Live MCP Verification

| Model | Calls | Errors | Prompt Tokens | Completion Tokens | Total Tokens | Tool Calls | Mean `tok/s` (Peak) | Mean TTFT |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: |
| `deepseek-v4-flash` | 11 | 1* | 10,367 | 9,609 | 19,976 | 7 | `25.58` (`28.10`) | `653.13 ms` (`276.64 ms` best) |
| `muse-glimmer-1.5-uncensored` | 1 | 0 | 1,402 | 341 | 1,743 | 0 | `11.04` | `2,242.49 ms` |
| `flux-schnell` | 1 | 0 | 0 | 0 | 0 | 0 | — (`55,520.69 ms` wall) | — |
| **Total** | **13** | **1*** | **11,769** | **9,950** | **21,719** | **7** | — | — |

*\*The single `HTTP 400` occurred when `IOrchestrator.Spawn` sent a `4,097`-token prompt + `8,192` `max_tokens` (`12,289` total) against vLLM's `--max-model-len 12288` limit.*

### 4.2 End-to-End MCP & Voice Functional Matrix

| Surface / Contract | Exercised Operation | Measured Outcome |
| :--- | :--- | :--- |
| **Calls `/ai/talk` Voice** | WebSocket `?conversation=direct` streaming `hello_ino_16k.pcm` | **PASS** — `listening` -> `speaking` -> `30,720 B` (`0.64s` @ 24 kHz PCM16) + `" Hello, welcome"` through `pgx-1:8000` -> `pgx-2:8998` |
| **Model Registry (`os.ai.registry`)** | `ReadRouterAsync(key="default")` | **PASS** — `selectedModelId="auto"`, `Light/Medium/Hard -> deepseek-v4-flash`, `Vision -> muse-glimmer-1.5-uncensored`, all `6` Spark modes ready, `bge-m3:latest` isolated as `["embedding"]` |
| **Model Fabric (`os.ai.fabric`)** | `DescribeCapabilitiesAsync`, `ClassifyJsonAsync`, `GenerateImageAsync` | **PASS** (9 modalities ready; strict JSON `"{\"nodes\":2,\"status\":\"ready\"}"`; `512x512` `397,259 B` PNG in `55.52s`) · *Note: `EmbedAsync` returned `2x256-D` zero vectors without local ONNX weights* |
| **Ino Composer (`screen_act`)** | Live chat ask (`appId="ino"`, `key="composer:chat"`) | **PASS** — `deepseek-v4-flash` accurately reported active PGX models/modes |
| **Agent Ask (`IAgentAsk`)** | `AskAgent` on `intochat/deep` & `intochat/uncensored` | **PASS** — `deepseek-v4-flash` (`1m35s`) and `intochat/uncensored` (`1m02s`) replied cleanly · *Note: `responseSchemaJson` test (`2m08s`) returned prose rather than strict JSON* |
| **Screen & Neuron Discovery** | `screen_list`, `neurons_list`, `ai.capability-index` (`ListAllAsync`) | **PASS** — `22` screen surfaces, `54` registered capabilities |
| **ArtCraft Studios** | `artcraft_studios_list`, `artcraft_tools_list(figcraft)`, `artcraft_workspace_write/read/list` | **PASS** — `18` studios listed, exact `63 B` round-trip on `verify/pgx-e2e.txt` |
| **Orchestrator (`ai.orchestrator`)** | `Active`, `Spawn` + `Steer` (`runId: 4740114b6cd44b5dbcc17277c1aaf9d4`) | **PARTIAL** — Control plane (`Spawn`/`Steer`) succeeded; background agent request hit `12288` context limit (`4097 + 8192 = 12289`) |
| **Memory (`os.memory`)** | `RememberPreferenceAsync` -> `GetContextAsync` -> `ForgetAsync` | **PASS** — Stored `mem-e39049c8e59f4cbf819e69648015c972`, recalled verbatim, and cleaned up (`true`) |

---

## 5. Follow-Ups & Observed Risks

1. **Orchestrator Prompt + `max_tokens` vs `--max-model-len 12288`:** `IOrchestrator.Spawn` sent `4,097` input tokens + `8,192` `max_tokens` (`12,289` > `12,288`). Increase `pgx` `--max-model-len` to `16384` (headroom exists with FP8 KV cache) or clamp `max_tokens` dynamically to remaining context in `NvidiaSparkEndpoints.ProxyChatCompletionsAsync`.
2. **Local ONNX Embedding Fallback:** `os.ai.fabric` `EmbedAsync` returned `2x256-D` zero vectors in dev without downloaded ONNX weights; Spark cluster or Ollama `bge-m3:latest` routing can back `EmbedAsync` when local ONNX isn't cached.
3. **`IAgentAsk` `responseSchemaJson` Enforcement:** `IModelFabric.ClassifyJsonAsync` produced strict JSON reliably, whereas `IAgentAsk.AskAgent` with `responseSchemaJson` returned narrative prose; propagate `response_format` consistently through `IAgentAsk`.
4. **`ai.brain-memory` Bridge Alias:** `neurons_call(contract="ai.brain-memory", method="SearchMemory")` threw `No grain or service contract bridge is registered` on `owner/ai.brain-memory/main`, while `os.memory` (`IMemory`) worked end-to-end.
