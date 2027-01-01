# IntoChat + 2x Lenovo ThinkStation PGX Cluster — Live MCP E2E Report

> **Status:** Checkpoint Report — **Suite 1 Complete (`100 / 400` Live IntoChat MCP Verifications)** · Suites 2–4 Pending  
> **Execution Method:** 100% Live `dotnet intochat.cs --dev` (`IntoChat.app` on macOS + `IntoChat.Kernel` on `http://127.0.0.1:65386`) driven directly through Antigravity IntoChat MCP (`intochat-dev` at `/brains/owner/mcp`, zero Python scripts)  
> **PGX Cluster Gateway:** `http://192.168.50.38:8000/v1` (`2x PGX Spark · 235/243 GiB UMA · 4/4 ready`)

---

## 1. Executive Summary

| Metric | Measured Result |
| :--- | :--- |
| **Live Cases Executed** | **`100 / 400`** (Suite 1 complete; `100` unique IDs `S1-001`..`S1-100`) |
| **Suite 1 Pass Rate** | **`80 / 100` (`80.0%`) passed · `20 / 100` (`20.0%`) failed** |
| **Live PGX Gateway Requests** | **`50`** (`35` DeepSeek-V4-Flash TP=2, `13` Muse-Glimmer-1.5-Uncensored, `2` FLUX.1-schnell) |
| **Total Tokens Generated / Processed** | **`44,106` tokens** (`13,144` prompt + `30,962` completion) |
| **DeepSeek-V4-Flash (284B NVFP4 TP=2)** | **`25.06 tok/s` avg** (`27.31 tok/s` peak) · **`2,120 ms` avg TTFT** (`4` streaming turns) |
| **Muse-Glimmer-1.5-30B-Uncensored** | **`11.89 tok/s` avg** (`12.02 tok/s` peak) |
| **Cluster Memory Snapshot (`free -h`)** | `pgx-1`: `118 GiB` used / `3.0 GiB` avail (`8.1 GiB` swap) · `pgx-2`: `116 GiB` used / `5.5 GiB` avail (`6.1 GiB` swap) |

### Key Live Bug Discovered & Fixed Immediately
While connecting live `dotnet intochat.cs --dev` to `http://192.168.50.38:8000/v1` via `IModelRegistry.SetIntoChatEndpointAsync`, `IntoChat.Kernel` threw:
`InvalidOperationException: MCP HTTP endpoint 'http://192.168.50.38:8000/v1/models' must use HTTPS.`
- **Root Cause:** `SecretSlotAuthHandler` in `sdk/IntoChat.Sdk.Connectors/Http/SoftwareHttpClientExtensions.cs` unconditionally attached `Authorization: Bearer secret://<brain>/provider.intochat.api_key` to `IntoChatInferenceHttpClient`, causing Ring-0 `SlotProxyAuthBridge` / `McpTransportSecurity.ValidateHttpEndpoint` to reject private-LAN cleartext HTTP (`192.168.50.38`).
- **Fix & Verification:** Scoped `SecretSlotAuthHandler` so `secret://` headers are injected only on `https://` or loopback URIs, never over cleartext private-LAN HTTP. Added regression unit test `SecretSlotAuthHandler_SkipsSecretInjectionOnCleartextPrivateLanHttp_WhilePreservingHttpsAndLoopback` in `tests/IntoChat.Tests.Unit/Security/Wave1SdkSecretsAndHttpFacts.cs` (`5/5` passed), verified `IntoChat.Architecture.Tests.Unit` (`97/97` passed), rebuilt `IntoChat.Kernel` Debug & Release (`0 warnings, 0 errors`), and confirmed live `SetIntoChatEndpointAsync` + `DescribeCapabilitiesAsync` immediately detected all 4 PGX Spark models.

---

## 2. Suite 1 Breakdown (`S1-001`..`S1-100`)

### 2.1 By Functional Category

| Category | Total | Passed | Failed | Pass Rate | Notes |
| :--- | :---: | :---: | :---: | :---: | :--- |
| **ArtCraft Cross-Studio UI** | 24 | 22 | 2 | `91.7%` | 13 live `screen_act` search/tab ops (`13/13`); 2 DeepSeek CoT budget truncations (`S1-066`, `S1-077`) |
| **Core Software** | 29 | 28 | 1 | `96.6%` | 10 live `screen_read` + 4 live `screen_act` + 14/15 live AI turns (`S1-086` truncated in CoT) |
| **FigCraft & Studios** | 27 | 22 | 5 | `81.5%` | 18 studios discovered, 15 studio tool schemas listed; 1 `artcraft_workspace_write` dev-mode gap; 4 Muse@350 empty-text failures |
| **Structured Classification** | 4 | 4 | 0 | `100.0%` | All 4 `IModelFabric.ClassifyJsonAsync` calls returned valid structured JSON |
| **EffectCraft & Tool Calls** | 14 | 4 | 10 | `28.6%` | 5 `artcraft_tool_call` failed (upstream WASM containers off in `--dev`); 5 CoT budget failures (`S1-036..038`, `S1-040..041`) |
| **FLUX ImageGen** | 2 | 0 | 2 | `0.0%` | Both concurrent (`S1-091`) and isolated (`S1-092`) `GenerateImageAsync` hit CUDA OOM on `pgx-2` |
| **Total (Suite 1)** | **100** | **80** | **20** | **`80.0%`** | Measured verbatim from `mcp_400_log.jsonl` via `jq -s` |

### 2.2 By Target Engine / Model

| Engine / Model Label | Total | Passed | Failed | Pass Rate |
| :--- | :---: | :---: | :---: | :---: |
| `kernel-mcp` (`screen_*`, `artcraft_studios_list`, `artcraft_tools_list`, `artcraft_workspace_*`) | 46 | 45 | 1 | `97.8%` |
| `deepseek-v4-flash` (`intochat/auto`, TP=2) | 34 | 28 | 6 | `82.4%` |
| `intochat/uncensored` (`muse-glimmer-1.5-uncensored`) | 13 | 7 | 6 | `53.8%` |
| `artcraft-figcraft` / `artcraft-effectcraft` / `artcraft-gridcraft` (`artcraft_tool_call`) | 5 | 0 | 5 | `0.0%` |
| `flux-schnell` (`IModelFabric.GenerateImageAsync`) | 2 | 0 | 2 | `0.0%` |

---

## 3. PGX Cluster Telemetry (Live Gateway & Node Memory)

### 3.1 Gateway `/cluster/metrics` Aggregation (50 Calls During Test)

| Model | Calls | Prompt Tokens | Completion Tokens | Total Tokens | Avg TTFT | p50 / p95 TTFT | Avg `tok/s` | Peak `tok/s` |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: |
| `deepseek-v4-flash` | 35 | 10,775 | 24,019 | 34,794 | `2,120 ms` *(4 streaming turns)* | `3,021.02 ms` / `3,021.02 ms` | **`25.06`** | **`27.31`** |
| `muse-glimmer-1.5-uncensored` | 13 | 2,369 | 6,943 | 9,312 | — *(non-stream CompleteAsync)* | — | **`11.89`** | **`12.02`** |
| `flux-schnell` | 2 | 0 | 0 | 0 | — | — | — | — |
| **Total** | **50** | **13,144** | **30,962** | **44,106** | — | — | — | — |

### 3.2 PGX Node Memory & Swap (`cluster/health` + `ssh free -h`)

| Node | IP (LAN) | Total UMA | Used | Free / Available | Swap Used | Co-Resident Services |
| :--- | :--- | :---: | :---: | :---: | :---: | :--- |
| **`pgx-1`** | `192.168.50.38` | `121.7 GiB` | `118.7 GiB` | `3.0 GiB` avail | `8.08 GiB` (`8.1 GiB`) | `vLLM TP=2` head (`:8001`), `llama-server` Muse (`:8002`), Gateway (`:8000`) |
| **`pgx-2`** | `192.168.50.186` | `121.7 GiB` | `116.2 GiB` | `5.5 GiB` avail | `6.11 GiB` (`6.1 GiB`) | `vLLM TP=2` worker, `PersonaPlex 7B` (`:8998`), `FLUX` shim (`:8003`, on-demand) |

---

## 4. Complete Verbatim Failure List (`20 / 100`)

1. **`S1-012`** (`kernel-mcp`, FigCraft & Studios): `artcraft_workspace_write` -> `InvalidOperationException: Workspace storage is not mounted and HostWorkspaceRoot is not configured.`
2. **`S1-022`..`S1-025`** (`intochat/uncensored`, FigCraft & Studios): `IModelFabric.CompleteAsync` with `maxOutputTokens=350` exhausted all 350 tokens inside `reasoning`, returning empty `text`.
3. **`S1-026`..`S1-030`** (`artcraft_tool_call` on `figcraft`, `effectcraft`, `gridcraft`): Failed in default `dotnet intochat.cs --dev` because upstream studio WASM MCP containers are not configured (`mcpConfigured: false`).
4. **`S1-036`..`S1-038`** (`deepseek-v4-flash`, EffectCraft): `IModelFabric.CompleteAsync` with `maxOutputTokens=1024` exhausted tokens inside thinking preamble before completing final answer.
5. **`S1-040`..`S1-041`** (`intochat/uncensored`, EffectCraft): `IModelFabric.CompleteAsync` with `maxOutputTokens=1024` spent all tokens inside `reasoning` trying to satisfy a 2-sentence constraint, returning empty `text`.
6. **`S1-066`** (`deepseek-v4-flash`, ArtCraft Cross-Studio UI): DeckCraft 3-slide pitch truncated mid-bullet at `maxOutputTokens=1500` after long CoT.
7. **`S1-077`** (`deepseek-v4-flash`, ArtCraft Cross-Studio UI): VectorCraft 24x24 SVG icon exhausted `maxOutputTokens=2048` in geometric reasoning before emitting `<svg>`.
8. **`S1-086`** (`deepseek-v4-flash`, Core Software): macOS shortcuts recommendation exhausted `maxOutputTokens=1800` inside reasoning before final bullets.
9. **`S1-091` & `S1-092`** (`flux-schnell`, FLUX ImageGen): Both concurrent and isolated `GenerateImageAsync` failed with `HTTP 500 sd-cli failed (-6): ggml_cuda_init ... CUDA error: out of memory` on `pgx-2` (`5.5 GiB` available UMA).

---

## 5. Findings & Actionable Recommendations

1. **CoT Token Budgets & Reasoning Parser:** Both `DeepSeek-V4-Flash` (without a vLLM `--reasoning-parser`) and `Muse-Glimmer-1.5-Uncensored` burn `350–1,800+` reasoning tokens before outputting concise answers when short limits are requested. With `systemPrompt` instructing direct answers + `maxOutputTokens >= 1600`, `Muse` jumped from `0/6` to **`7/7` (`100%`)** pass rate and `DeepSeek` hit **`28/34`** (including `4/4` `ClassifyJsonAsync`). Enabling a vLLM reasoning parser or setting higher default `MaxOutputTokens` on thinking models prevents empty/truncated replies in `IModelFabric`.
2. **`pgx-2` UMA Headroom for On-Demand `FLUX.1-schnell`:** Co-locating `vLLM TP=2` worker + `PersonaPlex 7B` leaves `5.5 GiB` available UMA on `pgx-2`, which causes `sd-cli` Q4_0 to OOM at CUDA init. Adding `--offload-to-cpu` / `--vae-tiling` in `flux-shim.py` or lowering `vllm --gpu-memory-utilization` slightly on `pgx-2` will restore `FLUX.1-schnell` availability alongside resident chat and voice.
3. **Default `--dev` ArtCraft Experience:** Setting a default dev `HostWorkspaceRoot` (or auto-mounting a workspace under `.intochat-os`) enables `artcraft_workspace_write` out of the box without manual config.

---

## 6. Pending Suites (`300 / 400` Remaining)

- **Suite 2 (`100` cases):** Memory E2E (`IMemory` Remember/Search/Supersedes/Forget, 256/768-D MRL `EmbedAsync`, live `IAiAsk` canary memory recall)
- **Suite 3 (`100` cases):** Ino Capabilities (`IOrchestrator` Spawn/Steer/Get, `ISkyDiveSession` + SSRF checks, `screen_list`/`screen_read`/`screen_act` Computer Use, `DescribeCapabilitiesAsync` / `OpenVoiceSessionAsync` / `TranscribeAsync` Mode-Awareness)
- **Suite 4 (`100` cases):** Multi-Model PGX Stress (`40` DeepSeek TP=2, `20` Muse Uncensored + `10` Muse Vision PNG, `20` PersonaPlex 7B voice sessions, `10` live cluster telemetry checks)
