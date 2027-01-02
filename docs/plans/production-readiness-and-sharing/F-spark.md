# Workstream F: Spark inference

- **Status:** Draft, part of [DESIGN.md](DESIGN.md). Nothing in this file is built.
- **Back to the master design:** [DESIGN.md](DESIGN.md). Its section 6 overrides this file wherever the two differ.
- **Read at:** DESIGN.md was first written at commit `05e5e1ffa6`. The workstream files, this one included, were read one commit later, at `c12f420992`, on branch `mac-optimizations`.
- **Milestones (DESIGN.md section 8):**
  - M1 Honest preview: F1, F1a, F2, F2a, F6, F7, F8, F9, F10
  - M2 Daily loop and LAN cluster: F2b, F3, F3a, F4, F4a, F5, F11, F11a, F12, F12a, F13, F14, F16, F17, F18, F18a
  - M3 Pairing: F15
  - M4 Sharing and release: F15a, F19
  - Section 8 names the numbered steps. A step with a letter sits with the step that first needs it: F1a and F2a in M1, the other lettered steps in M2 or later as listed here.

How this file was made: the workstream design and the reviewer's attack on it were merged by an editor. The code seams named under "Reuse" were opened and their line numbers checked at the commit named above. Public facts were looked up by the designer and the reviewer through a summarising fetch; the editor did not read those pages again. After a builder check and a consistency check of all nine files, this file was brought in line with the rewritten DESIGN.md; the last section lists those changes. A recheck of the nine files then found places where two files did not meet; each was ruled on, and a second pass applied the rulings that touch this file (the list "Second pass" in the last section). **Nothing was built, run or measured, and nobody logged in to the boxes.** Every statement about the boxes comes from files in the repository.

---

## Goal

Turn the two GB10 boxes into one shared inference service that a team of two to five can rely on:

1. Speed is changed only by recorded trials that can be repeated. No speed figure is promised.
2. The gateway tells the truth about what is loaded and never sends a request to a model the caller did not ask for without saying so.
3. Every request carries a caller. Slots are shared fairly across chat, image and voice, and people can see which devices are using the cluster.
4. The cluster's services, models and settings are described in the repository, so a second cluster can be built by following it.

As an IntoChat device the cluster is one kernel, on the head node. The worker node runs engines and no kernel (DESIGN.md 6.13). Where this file says "the cluster's kernel", it means that one process.

Nothing here needs a change to `framework/src`.

## What is true today

Read from code at the commit named at the top. The gateway is the software package `software/nvidia/spark`, which runs inside the kernel on the head node.

| # | Fact | Evidence |
| :-- | :--- | :--- |
| 1 | The only access check is "the caller's address is private". A request with no address counts as trusted. The third-party VPN's address range is built into the check. | `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs:58-74` (line 61, line 70) |
| 2 | Any model id that is not a Muse name is sent to DeepSeek and answered with 200. A request that contains an image is moved to the uncensored Muse model whatever id it asked for. | `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs:96-121` |
| 3 | Both models are clamped against one context number (12,288). Muse runs with 8,192. | `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs:123`; `software/nvidia/spark/NvidiaSparkOptions.cs:31-32`; `eng/spark/docker-compose.pgx1.yml:27-28` |
| 4 | The status counts a backend as ready when it is only able to start. The status is "ok" if any one backend is up. The summary starts with a fixed text about two boxes. | `software/nvidia/spark/Internal/NvidiaSparkClusterService.cs:89-90`, `:97-105`, `:109`, `:390-393` |
| 5 | Every health call and every `/v1/models` call probes the engines (2 s limit each) and may read the worker's memory over ssh (3 s limit). The UDP responder does the same before each reply, and one socket error ends its loop. The desktop waits 650 ms for a reply. | `software/nvidia/spark/Internal/NvidiaSparkClusterService.cs:74-81`, `:118-120`, `:302-316`, `:340-344`; `software/nvidia/spark/Internal/NvidiaSparkDiscoveryResponder.cs:22-54`; `sdk/IntoChat.Sdk.AI/Registry/SparkClusterStore.cs:176` |
| 6 | An image job stops the Muse container without checking for a reply in flight. The Muse idle timer runs from the start of the last request. An image job that times out leaves no metrics row. | `software/nvidia/spark/Internal/NvidiaSparkClusterService.cs:234-245`, `:153`, `:362-388`; `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs:244` |
| 7 | On the Spark's own kernel a second chat path posts straight to the engine: text only, no streaming, no clamp, no metrics. Two settings fields of the package are read by nothing. | `software/nvidia/spark/Internal/NvidiaSparkAccelerator.cs:52-109`, `:124-125` (a search of `*.cs` and `*.dart` finds no reader) |
| 8 | Voice is one session for the whole cluster. A new call cancels the running one. The gate is a static field. | `software/nvidia/spark/Internal/NvidiaSparkPersonaPlexBridge.cs:14-47` |
| 9 | Metrics are the last 2,000 rows in memory. A row has no caller. Any caller on a private address can reset them. | `software/nvidia/spark/Internal/NvidiaSparkMetrics.cs:7-29`; `software/nvidia/spark/Internal/NvidiaSparkJsonContext.cs:54-68`; `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs:38-43` |
| 10 | The desktop takes the first UDP reply from any machine, saves its address and uses it. Chat, image and both voice clients read that saved record directly. A typed address in registry state wins over the saved record. | `sdk/IntoChat.Sdk.AI/Registry/SparkClusterStore.cs:171-201`, `:113-135`; `software/intochat/assistant/Internal/Providers/IntoChatClusterDiscovery.cs:34-43`; `software/intochat/assistant/Internal/ModelFabric.cs:187-191`; `software/intochat/perception/Internal/PersonaPlexVoiceBackend.cs:31`; `software/intochat/calls/Internal/CallsVoiceAndEndpoints.cs:1067-1077`; `software/intochat/assistant/Internal/ModelRegistry.cs:362-365` |
| 11 | The desktop's chat pipeline for the cluster retries timeouts and 429, 502, 503 and 504 twice, opens a circuit breaker after failures, and gives up on the first streamed update after 120 s. A role bound to the cluster is one client with no fallback. | `software/intochat/assistant/Internal/Providers/ProviderHttpClients.cs:113-139`, `:577`, `:223-228` |
| 12 | The desktop's voice client is a plain `ClientWebSocket` with no options set, so a refusal before the upgrade surfaces only as an exception. | `software/intochat/calls/Internal/CallsVoiceAndEndpoints.cs:647-658` |
| 13 | Every default install has the brain id `owner`, and the HTTP egress layer falls back to it. So the brain id cannot tell two teammates apart. | `sdk/IntoChat/Software/IntoChatOSNames.cs:5`; `sdk/IntoChat.Sdk.Connectors/Http/SoftwareHttpClientExtensions.cs:66` |
| 14 | Code defaults and the files under `eng/spark` contain a personal user name, paths under a personal home folder and LAN addresses. | `software/nvidia/spark/NvidiaSparkOptions.cs:16-26`; `software/nvidia/spark/Internal/NvidiaSparkClusterService.cs:239`, `:381`, `:392`; `eng/spark/intochat-spark.service:8-23`; `eng/spark/docker-compose.pgx1.yml:59-62`, `:81`; `eng/spark/docker-compose.pgx2.yml:22-25`, `:44` |
| 15 | The unit file runs a hand-published binary from a home folder. Its description says auto-update is enabled; the update path is a comment. It sets a release channel that only the supervisor's updater reads, and the unit starts the bare kernel. It binds every interface. It sets only `INTOCHAT_HOME`. It turns memory storage "off" and Postgres off, which by the kernel's code falls back to memory without saying so. | `eng/spark/intochat-spark.service:2`, `:10-13`, `:17-19`, `:25-26`; `os/IntoChat.OS/Updates/VelopackAppUpdater.cs:23`; `os/IntoChat.Kernel/Hosting/RuntimeHostStorageConfiguration.cs:33-37` |
| 16 | Both container images are floating tags. The engine's flags are one folded string inside a `bash -lc` command with a fixed 8-second sleep between starting Ray and starting the engine. Prefix caching is on. | `eng/spark/docker-compose.pgx1.yml:3`, `:40`, `:78-102` |
| 17 | The gateway starts Muse with `docker compose ... up` and passes no env file. | `software/nvidia/spark/Internal/NvidiaSparkClusterService.cs:178-182` |
| 18 | The existing report gives 27.61 tokens per second single stream and 72.95 at four streams. Its "0/358 acceptance" cell has no log in the repository. Its memory snapshot shows about 25.8 GiB free on the head node and 6.5 GiB on the worker. It names the unit differently from the file in the repository. | `docs/reports/pgx-cluster-400-e2e-benchmark-report.md:3`, `:14-16`, `:50-51` |
| 19 | Speculative decoding was committed once, in one commit that also turned on expert parallel, raised max-num-seqs to 16 and changed the memory share and the context length. The next commit, two hours later, moved the file to `eng/spark/` and left all of those flags out. | `git show 92dff39500 -- deploy/pgx/docker-compose.pgx1.yml`; `git show 62e76a7bf3:eng/spark/docker-compose.pgx1.yml` |
| 20 | The package's tests cover six pure functions. Process calls are a private static method, memory and file checks read the real system, and there is no test host for the routes. | `software/nvidia/spark/Specs/NvidiaSparkFacts.cs:15-154`; `software/nvidia/spark/Internal/NvidiaSparkClusterService.cs:64-72`, `:411` |
| 21 | Texts that the running configuration does not back: the package description says "TP=2+MTP"; two desktop labels say "1M"; an earlier plan asked for context 16,384 while compose has 12,288. | `software/nvidia/spark/NvidiaSparkSoftware.cs:25`; `software/intochat/assistant/Internal/Providers/IntoChatClusterDiscovery.cs:230`, `:236`; `docs/plans/spark-calls-media-velopack/PLAN.md:21`; `eng/spark/docker-compose.pgx1.yml:91` |
| 22 | The desktop believes DeepSeek has 131,072 tokens of context and asks every route for at least 16,384. | `sdk/IntoChat.Sdk.AI/Models/KnownModels.cs:11`; `software/intochat/assistant/Internal/ModelRegistry.cs:137` |
| 23 | The Settings cluster line refreshes only when the person presses Refresh. `Show` saves grain state on every call; `ShowEphemeral` does not. | `software/intochat/settings/Internal/Panes/AiProvidersScreen.cs:496-500`, `:1050-1054`; `sdk/IntoChat.Sdk.UI/Screens/Screen.cs:53-57`, `:59-80` |
| 24 | The code shows a release job that publishes a self-contained linux-arm64 kernel tarball and writes a checksum file. That publish does not use Native AOT. | `.github/workflows/_release-packages.yaml:46-49`, `:58-65` |
| 25 | The macOS runner's file `ui/macos/Runner/Info.plist` has no Local Network usage text; only the iOS one has. | a search for `NSLocalNetworkUsageDescription` under `ui/` finds only `ui/ios/Runner/Info.plist:56` |

## Approach

The work has four parts. They are built in the order of the step table below.

- **Measure first.** A bench tool and a result format in the repository, a preflight that records what really runs on the boxes, a memory baseline, then trials of speculative decoding and of context size. Each trial changes one thing and leaves a result folder.
- **Make the gateway correct as it is.** One model table, a status that says what is loaded, a Muse and image lifecycle that kills nothing in flight, one chat path, and a desktop that asks before it uses a cluster it found.
- **Share it.** One place in the gateway that says who is calling, a fair queue, usage per device, and a card in Settings. Before pairing exists the caller is a label. When workstream E delivers pairing and the tunnel, the same place reads the paired peer and its scopes.
- **Make it rebuildable.** Neutral defaults, one site settings file, the services and a model manifest in the repository, the unit that really runs, and a pinned update script.

### What changed because of DESIGN.md section 6

| Section | What this file now does |
| :--- | :--- |
| 6.1 One state store | The cluster's kernel keeps its state in the in-process SQLite store from step A6, and refuses to start when it cannot. No Postgres container is added to the compose files. |
| 6.2 One identity | The caller label before pairing is the device id and display name that step E2 creates. E2 is in M1, so the label has its source before F11a (M2). The brain id is never used as the label, and this workstream creates no device id of its own. Once paired, the cluster is a shared box: a person's machine holds scopes on it, and the box holds none on that machine, is never marked an own device and is not trusted as a publisher. |
| 6.3 One transport | Nothing here uses or waits for the listener on port 7443. LAN sharing before pairing uses the label and the LAN rule. F15 uses the stream tunnel through the one seam from step E4: an HTTP handler and a WebSocket connection for a device id. There is no local port, and no code of this workstream is handed an address for a paired cluster. The seam is keyed by the device id of the paired peer, never by an Iroh node id or a brain id. Where this file says "discovery by peer id" it uses DESIGN.md 6.9's name for step E9; the id that E9 finds and saves is that device id. |
| 6.4 One way to decide access | F15 reads the peer and its scopes from the cluster kernel's own peer record. No grant header and no client certificate is read by the gateway. Of E's six scopes the gateway uses three: `compute.infer`, `compute.image` and `compute.voice`. |
| 6.5 Peers survive a restart | The cluster needs no database for pairing. Peers live in E's file store (step E2a) beside the key store of step E2, under the one home folder that F18 sets. |
| 6.6 Only a person | No gateway route is a person-only action. Opening a pairing window on the cluster, confirming a pairing, changing a peer's scopes on it and revoking a peer are done with the commands from step E7a, run on the head node by the kernel's operating-system user, which holds the presence token (step E4b). F18's unit sets the setting, named by E4b, that makes the kernel write its presence file readable only by that user. From F18a on that user is the service user, and every person-only command on the box is run as that user. A process that reaches the gateway on the loopback address is an agent. The loopback-only routes of F11 (metrics reset and the like) are none of the person-only actions. |
| 6.9 Owners | F owns the cluster unit file (F18); step A9 is a pointer to it. F hardens the existing UDP discovery (F7, F10), with a cluster id and a name in the beacon. E's discovery by peer id replaces it at E9; F15 then stops using the UDP path for a paired cluster, and F15a deletes it. F15 owns every scope declaration in `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs`; E9 does not edit that file, and the two steps land together. E owns the Mesh Devices screen (E7), where the cluster appears as a peer row; F never edits that screen. C owns the Settings package; F adds its card through C's pane structure (C-S1). The edits that F6, F8, F10, F11a, F12a, F14 and F15 make in the assistant and settings packages are made by F on top of C's latest wave and reviewed by C's lane. B adds the macOS Local Network usage text (B8). Document corrections go to A15, except the benchmark report, which F5 rewrites. |
| 6.10 Usage | Use is counted per device and kept as a small daily total in the cluster kernel's own state store, so it survives a restart (F13). It is shown in the cluster card in Settings (F14). No prompt text and no request log are kept. The Usage app and `ICompute` are not used; workstream C deletes them. |
| 6.11 The third-party VPN | Its address range is no longer built into the gateway. It is a visible entry in the site settings file and no default in code, kept until the two-machine test outside the LAN (E11) has passed. When F18 moves the existing cluster to the site file it writes that entry switched on, so nothing that is reachable today stops being reachable. After that test the gateway stops listening on every interface and the entry is removed (F15a). A way to reach the boxes that does not depend on IntoChat stays in the runbook for good. |
| 6.13 What runs on the cluster | The head node runs the bare kernel from the linux-arm64 kernel tarball, started by systemd (F18) and updated by F18's pinned script, which a person runs. There is no supervisor and no self-update. The worker node runs no kernel. F18 installs from the first pre-release (step A16a). No step here waits on the private cloud repository; fail-loud storage ships in cluster builds. |

### Experiment protocol

This is the protocol that F1 to F5 follow. **No speed figure is promised.** The only measured figures are the ones in the existing report (fact 18), and the flags they were taken with have changed since.

#### What public sources confirmed

Looked up by the designer through a summarising fetch. Every flag must be read again in the engine's own help text on the day it is used (F2 records that text).

| # | Confirmed | Source |
| :-- | :--- | :--- |
| 1 | The engine takes `--speculative-config` as JSON (method, model, number of speculative tokens, draft sample method and more). The documentation names the methods ngram, mtp, draft_model, dspark and EAGLE. It says a configured method is never changed to fit the checkpoint, and that `mtp` needs a checkpoint with a multi-token prediction (MTP) head. | https://docs.vllm.ai/en/latest/api/vllm/config/speculative/ |
| 2 | `deepseek_mtp` is a method name in public use. A public repository that holds only the MTP head uses it with two speculative tokens and lists one MTP layer. So `deepseek_mtp` looks like the way to load the head as a separate draft, and `mtp` is the built-in head. | https://huggingface.co/ycui7/DeepSeek-V4-Flash-MTP |
| 3 | `dspark` is a documented method and arrived in engine version 0.25.0. It is a draft module fused into other full checkpoints of about 155 to 167 GB; no small separate draft model exists for it. The recipe uses seven speculative tokens with probabilistic sampling. The 0731 checkpoint has no MTP head. | https://recipes.vllm.ai/deepseek-ai/DeepSeek-V4-Flash-0731 |
| 4 | The recipe lists the NVFP4 checkpoint with MTP as its draft type, says the MTP head stays FP8 in it, gives three speculative tokens for the preview family, and for two DGX Sparks names tensor parallel 2 and the image family this cluster uses. | https://recipes.vllm.ai/deepseek-ai/DeepSeek-V4-Flash |
| 5 | Acceptance can be read from four Prometheus counters: drafts, draft tokens, accepted tokens, verified tokens. Acceptance rate is accepted tokens divided by draft tokens. Mean acceptance length is one plus accepted tokens divided by drafts. A per-request flag (marked experimental) adds the same numbers to the final usage chunk. | https://docs.vllm.ai/en/stable/features/speculative_decoding/acceptance_metrics/ |
| 6 | Figures others published. An NVFP4 build that keeps the MTP head, on four datacentre GPUs: acceptance 58 to 88% on real tasks and 10.75% on random prompts. DSpark on eight datacentre GPUs: 1.81 times at one stream, 1.04 to 1.31 times at 4 to 16 streams. DSpark on two Sparks with 50 requests at once: 48.6 to 71.6 tokens per second in total, acceptance 27 to 48%, three draft tokens best, memory share 0.8, patched images, and crashes for some people with the speculative config on. | https://huggingface.co/canada-quant/DeepSeek-V4-Flash-NVFP4-FP8-MTP ; https://forums.developer.nvidia.com/t/new-deepseek-v4-flash-dspark/374739 ; https://forums.developer.nvidia.com/t/instructions-for-running-deepseek-v4-flash-with-dspark-using-eugrs-repo/376220 |

Looked up by the reviewer:

| # | Confirmed | Source |
| :-- | :--- | :--- |
| 7 | The `latest` tag of the engine image was the same as a nightly tag of early November 2026 and had not moved for about two months. Whether the boxes hold that digest is not known. | https://hub.docker.com/r/eugr/spark-vllm-b12x/tags |
| 8 | A Compose override replaces `command`, `entrypoint` and the health check test whole. Nothing is appended. | https://docs.docker.com/reference/compose-file/merge/ |
| 9 | On this hardware the CUDA memory query does not count memory the kernel could reclaim, and NVIDIA tells users to drop the buffer cache before starting an application. | https://docs.nvidia.com/dgx/dgx-spark/known-issues.html |
| 10 | A .NET `ClientWebSocket` exposes the status and headers of a refused upgrade only when `CollectHttpResponseDetails` is set. The body is not available. | .NET documentation for `ClientWebSocketOptions` |

#### What public sources did not confirm

- Which engine version and image digest is on the boxes, and whether that build accepts `mtp`, `deepseek_mtp` or `dspark`.
- Whether the checkpoint files on the boxes contain `mtp.*` tensors. The vendor's model card says nothing about MTP. One other NVFP4 build is documented to have lost the MTP weights because the loading class ignores those keys.
- Any measured single-stream figure for DSpark on two Sparks. Only forum thread titles claim 60 to 67 tokens per second.
- The "0/358" cell. Nothing public and nothing in the repository explains it.
- One third-party model card claims NVFP4 is "storage only, not compute" on consumer chips of this family and groups the DGX Spark with them. This was not verified. If it is true, the choice of checkpoint matters more than speculative decoding.

#### Verdict on the outside diagnosis

- "One MTP layer with idle weights": consistent with the public documentation, not verified on the boxes. F2 checks it.
- "The build supports `deepseek_mtp` and `dspark`": both method names appear in public sources; not verified for this image.
- "A separate small drafter roughly doubles single-stream speed": the framing is off. The drafter is a different checkpoint of about 160 GB. Gains of 1.5 to 1.8 times at one stream are published for datacentre GPUs, far less with several streams, and there is no verified single-stream figure for two Sparks. Treat it as a trial.

#### Rules for every trial

1. A trial is one small env file under `eng/spark/trials/` that changes exactly one variable from the adopted state (`eng/spark/trials/adopted.env`). The engine command in compose is built from variables (F2b), so the difference between two trials is one line that a person can read.
2. The engine is restarted only with the restart script (below), and only when the status shows nobody active.
3. The full bench matrix runs (F1): five prompt kinds at 1, 2 and 4 streams, one warm-up and five measured runs per cell, once at temperature 0 and once with the sampling settings the desktop's chat turn sends.
4. The baseline is run again at the end of each trial day. If it differs from the morning baseline by more than 5% in median single-stream tokens per second, that day's results are marked and repeated.
5. A cell is marked "contended" and left out of the summary if any other caller was active during the cell or in the ten minutes before it.

#### Trial order

| Trial | The one change | Runs when |
| :--- | :--- | :--- |
| T1 | None. Today's flags at the pinned image digest. | Always, first. |
| T2 | The built-in draft head with one speculative token. Nothing else. | The preflight shows the build accepts `mtp`. |
| T3 | Two speculative tokens. | T2 was not abandoned. |
| T4 | Three speculative tokens (the public recipe value). Acceptance is recorded per position, because with one MTP layer the later tokens reuse the same head. | T3 gained at least 3% over T2. |
| T5 | The MTP head loaded as a separate draft (`deepseek_mtp`, two tokens). | Only if the preflight or T2 shows the built-in head missing or acceptance near zero, and the build accepts the method. |
| Extra | Expert parallel alone against the baseline, to separate what the earlier commit mixed together (fact 19). | Optional. |
| T6 | The fused-draft checkpoint (`dspark`): three, then five, then seven tokens; greedy and probabilistic sampling as separate trials. | Only as step F4a, with the owner's approval. |
| T7 | KV cache type: fp8 as now against the engine default, and the indexer type from the public recipe if the build accepts it. | Optional, after T1 to T5. |
| T8 | Context length 16,384. Record the KV capacity line, the cold time to first token with the 6,000-token prompt, and memory. | After the speculative setting is adopted or abandoned. |
| T9 | Four against six parallel sequences, because sharing may prefer more slots over speed per stream. | Optional. |

If the iteration must be shortened (DESIGN.md section 9, cut 2), only T1 and T2 run. T3 to T9 are then dropped, F5 only rebuilds the report from those two result folders, and the report says so. F19 stays.

#### Stop rules

- **Revert at once** on any of: an out-of-memory kill; a sustained memory stall (the Linux pressure-stall "full" figure above zero for 30 s); swap-in during decoding; any 5xx answer in a cell; a tool call that does not parse; a failed quality check.
- **Abandon a branch** when acceptance is under 20% on both prose and code with the draft weights confirmed loaded, or when the single-stream gain is under 10%.
- **Stop adding tokens** when the gain over the previous trial is under 3%, or when the four-stream total drops by more than 5%.
- **Adopt** only if all of these hold: median single-stream tokens per second at least 10% above the baseline; four-stream total no worse than 5% below it; median cold time to first token no worse than 20% above it; the quality check is met; the memory rule below is met.
- **Time box.** T2 to T4 are planned as one trial day. All trials together stop after one week of trial days unless the owner extends it (DESIGN.md section 10, decision 8). Both figures are sizes for planning, not promises (see the note at the top of "Steps").

#### Quality check

Exact comparison of text with the baseline is not used: two baseline runs can differ, and a different checkpoint always will.

- A fixed set of 25 tasks, each with a rule a program can check, run at temperature 0:
  - ten tool-call tasks: the reply must be a tool call that parses, names the expected function and carries arguments that fit the tool's schema and the expected values;
  - ten questions with one checkable answer (arithmetic, a value to be read out of a supplied passage, the output of a short program): the final answer must match a fixed pattern;
  - five code-edit tasks: the returned code must contain the required change, checked by one fixed rule per task.
- The baseline runs the set three times. The floor is its lowest pass count.
- A trial meets the check when its pass count is at most one below the floor and it has no tool-call parse failure.
- The builder chooses the tasks (DESIGN.md section 12). The tasks and rules are committed next to the bench prompts.

#### Memory rule

- F3 measures, per node, the level of free memory below which an on-demand start failed or swap-in appeared during decoding. That measured level is the reserve. A flat 8 GiB was proposed and dropped: the worker has about 6.5 GiB free in the report (fact 18), so a flat check would refuse everything.
- The gateway checks the reserve only when it starts an on-demand backend, and only on the node where that backend starts.
- A trial meets the rule when the lowest free memory seen on each node during the matrix stays above that node's level, and when, straight after the matrix, a Muse start and one 512 by 512 image both complete with voice in the state that F3's cold-start figure sets (loaded, or on demand; see F3).

#### Restart script

One script on the head node, `eng/spark/restart-engine.sh`, run by a person with shell access. It is the only way an engine is restarted during trials.

1. Refuse to run if the status shows a caller active, unless forced.
2. Stop the engine on the head node and the worker's Ray process.
3. On both nodes run `sync` and drop the page cache (source 9). This needs root.
4. Start Ray on the head node, start the worker, and wait, with a limit, until the worker is listed. This replaces the fixed 8-second sleep (fact 16).
5. Start the engine with the trial's env file and wait, with a limit, for its model list.
6. Write into the trial's result folder: the flag list, both image digests, the engine version, the engine's start-up line that states the KV cache capacity, and the time the start took.
7. If the engine is not ready within the limit, start again with `eng/spark/trials/adopted.env` and record the failure.

#### Where raw results are stored

- One folder per run under `docs/reports/spark-results/<date>-<id>/`, committed to git. The files are small.
- Files: `config.json`, `runs.jsonl` (one line per request), `engine-before.json`, `engine-after.json`, `memory.jsonl`, `summary.md`. The summary is generated from `runs.jsonl` alone.
- `config.json` holds only keys from a fixed list: trial id, flag list, image digests, engine version, repository commit, bench version, sampling settings. The rendered compose file and the env file are never stored, because rendering inlines the env file, which very likely holds a model-hub token.
- No result file holds an address, a host name, a user name or a home path. The preflight folder is assembled by hand, so it is scrubbed before it is committed, and the guard test from F16 covers the results folder.
- The report in `docs/reports/` is rebuilt from these folders (F5, F19). A figure with no folder behind it is not reported.

## In scope / Not in scope

**In scope**

- A bench tool, fixed prompts, a quality check and a result format in the repository.
- A preflight record of what runs on the boxes, and both container images pinned by digest.
- A memory baseline for today's flags and a memory rule for on-demand starts, enforced by the gateway.
- Trials of speculative decoding in a fixed order with stop and adopt rules, then KV cache type and context 16,384.
- Gateway correctness: model ids, per-model context, backend states, the Muse and image lifecycle, the discovery responder, removal of the second chat path.
- Desktop: confirm a discovered cluster before anything is sent to it.
- One place in the gateway that says who is calling: a label on the LAN now, the paired peer and its scopes when E delivers.
- The scope that each gateway route needs, declared in this workstream (F15).
- Admission and a fair queue across chat, image and voice; clear busy answers that the desktop shows once.
- Use per device, kept on the cluster as a small daily total that survives a restart, without prompt text.
- The cluster card in Settings, bound to real status.
- Neutral defaults, one site settings file, compose files built from variables, the voice unit, a model manifest, a runbook.
- The unit that really runs, one home folder, durable state through the kernel's own store, a pinned update script, a service user.
- Deleting what this replaces: the address-only check, the two dead settings fields, the direct engine chat client, stale MTP wording, the auto-update wording in the unit.

**Not in scope**

- Any change to `framework/src`.
- Pairing, device keys, the stream tunnel, relay, discovery by peer id, access from outside the LAN. Workstream E builds these; this file says what it needs from them.
- The Mesh Devices screen, including its constant 142.5 tokens per second, its benchmark button and its "Share Idle GPU" toggle. E owns that screen (step E7) and shows the cluster there as a peer row; D hides it until then.
- The example address in the Settings and onboarding placeholders. Workstream C removes it (step C-S6).
- The Usage app and `ICompute`. Workstream C deletes them (step C-S5).
- Trimming a long chat to the model's context size. Workstream C does it (step C-A9); F6 supplies the size per model.
- Hard quotas, billing or money budgets for cluster use. A log of single requests and a usage history route (cut by the review; see the findings table).
- A v2 compute pool: no compute router, no delegation chains, no attestation, no pooling of other people's GPUs.
- Embeddings on the cluster (the default embedding model is step C-A5), new models, or making Muse, FLUX or voice faster.
- A second voice engine or voice with several parties.
- Queue position inside the chat transcript. The Settings card shows it.
- Repairing the release pipeline or the desktop auto-update (workstream A). This workstream needs the first pre-release (step A16a), which contains the linux-arm64 kernel tarball, and for F15 the native mesh library inside that tarball (step A10).
- What else the kernel serves on its LAN port (update endpoints and the like). DESIGN.md 6.9 gives kernel HTTP security to E and the security pull requests in A3.
- Storing desktop data on a Spark (workstream H). F16's example site file only carries the two settings that step H1a defines.
- A one-command installer and a rebuild by tearing down a working node (both cut by the review).
- Postgres on the Spark (DESIGN.md 6.1).
- A kernel on the worker node, a supervisor on the cluster, or self-update there (DESIGN.md 6.13).
- Marking the cluster as anybody's own device, any call from the cluster into a paired person's brain, and calls between two people's brains (DESIGN.md 6.2).
- The macOS Local Network usage text. Workstream B adds it (step B8).
- Any companion binary inside a desktop bundle. This workstream names none and ships none there.

## Steps

28 steps: 6 small, 17 medium, 5 large. The second pass added no step and changed no size; it moved F10 to M1. By milestone: 9 steps in M1, 16 in M2, 1 in M3, 2 in M4. Two of the steps are conditional: F3a is built only if F3's measurement calls for it, and F4a runs only with the owner's approval.

Build order, top to bottom. Sizes: S under a day of agent work, M one to three days, L more. These durations, and the trial days and one-week periods named elsewhere in this file, are sizes for planning, not promises.

| Step | Title | Size | Milestone | Needs a person |
| :--- | :--- | :-- | :-- | :--- |
| F2 | Preflight: record what runs on the boxes, pin both images | S | M1 | shell on both boxes |
| F1a | Seams and a test host for the Spark package | M | M1 | no |
| F1 | Bench tool, prompts and result format | L | M1 | a Mac on the LAN for the last check |
| F2a | Interim way to put a gateway build on the head node | S | M1 | shell |
| F6 | One model table | M | M1 | no |
| F7 | Truthful status and a responder that answers at once | M | M1 | a Mac on the LAN for the last check |
| F8 | Muse and image lifecycle | M | M1 | a Mac on the LAN for the last check |
| F9 | Remove the second chat path | S | M1 | no |
| F10 | Desktop: confirm a discovered cluster before use | M | M1 | no |
| F2b | Trial plumbing: engine command from variables, trial files, restart script | M | M2 | shell for the last check |
| F3 | Memory baseline and the memory rule | M | M2 | shell |
| F3a | Voice on demand (only if F3 measures a cold start of 20 s or less) | M | M2 | shell |
| F4 | Speculative decoding trials T1 to T5 | L | M2 | shell, quiet windows |
| F4a | Fused-draft checkpoint trial T6 (only with owner approval) | L | M2 or later | shell, quiet windows |
| F5 | KV cache type, context 16,384, report rebuilt from results | M | M2 | shell |
| F11 | Caller seam on every gateway route, with the LAN rule | M | M2 | no |
| F11a | Desktop sends the device label | S | M2 | two machines for the last check |
| F12 | Admission and a fair queue | L | M2 | no |
| F12a | Desktop shows a busy answer once | M | M2 | two machines for the last check |
| F13 | Use per device, kept on the cluster across restarts | M | M2 | shell for the last check |
| F14 | Cluster card in Settings | M | M2 | a machine on the LAN for the screenshot |
| F16 | Neutral defaults, one site settings file, guard test | M | M2 | no |
| F17 | Services and models in the repository | M | M2 | shell |
| F18 | The unit that really runs (step A9 points here) | M | M2 | shell |
| F18a | Service user | M | M2 | shell |
| F15 | Paired callers through the tunnel | L | M3 | two machines, shell on the head node |
| F15a | Close the LAN path | S | M4 | shell, owner's go-ahead |
| F19 | Verification pass and final report | S | M4 | shell |

### F2. Preflight: record what runs on the boxes, pin both images

- **What.** A person with shell access on both boxes runs read-only commands and commits the scrubbed output as the first result folder. Schedule this first: everything measured later depends on it, and it waits on the owner.
  - The digest of the engine image on each box and of the llama.cpp image on the head node, compared with the digest the public tag points at (source 7).
  - The engine version, and its help text for the speculative and per-request metric flags.
  - Which speculative methods the build accepts. This is checked by loading the engine's config class in a throwaway container on the head node. It needs no engine restart. The worker has too little free memory for it.
  - The model folder's `config.json` (number of MTP layers, any dspark block), the count and type of `mtp.*` tensors in the weight file headers, and which repository and revision the checkpoint came from.
  - The names of the variables in the env file that compose reads. Secret values are left out and addresses are replaced.
  - The units as installed, with their names (the report and the repository disagree, fact 18), including the voice unit.
  - Free memory, swap size and swappiness on both nodes.
  - The head node's glibc version and the CPU features its processor reports. Step A10 takes the floor for the native mesh library in the linux-arm64 kernel tarball from these two values. The worker node runs no kernel, so its values are not needed for that.
  - Then pin both images by digest in the compose files.
- **Reuse.** The image is already a variable with a default: `eng/spark/docker-compose.pgx1.yml:40`, `eng/spark/docker-compose.pgx2.yml:3`. The llama.cpp image is a literal at `eng/spark/docker-compose.pgx1.yml:3`.
- **Files.** `docs/reports/spark-results/<date>-T0-preflight/*`; `eng/spark/docker-compose.pgx1.yml`; `eng/spark/docker-compose.pgx2.yml`.
- **Done when.** The folder is merged and answers each of these in one line: engine version; image digest on each box and whether the two boxes match; MTP weights present, yes or no; the build accepts `mtp`, `deepseek_mtp`, `dspark`, yes or no for each; the variable names in the env file; the names of the installed units; the head node's glibc version; the head node's CPU features. Both compose files name both images by sha256 digest. The folder holds no secret value, address, user name or home path. Needs a person with shell access.
- **Size.** S.
- **Depends on.** Shell access (DESIGN.md section 10, decision 10).

### F1a. Seams and a test host for the Spark package

Added by the review. Most "done when" lines in F3 and F6 to F13 need the gateway to run against fakes, and the package has no seams for that (fact 20).

- **What.** Put three things behind small interfaces: a process runner, a node memory reader (local, and the worker over ssh) and a file probe. Make the voice session gate an instance in place of the static field. Add a test host that maps the package's routes with fake engines behind the named HTTP client and a fake clock. No behaviour changes.
- **Reuse.** The private static process method at `software/nvidia/spark/Internal/NvidiaSparkClusterService.cs:411-439`; the memory reads at `:64-72` and `:318-360`; the file checks at `:90`, `:169-176`, `:231-232`, `:390-393`; the named HTTP client at `:18`; the clock already passed in at `:15` and `:22`; the static gate at `software/nvidia/spark/Internal/NvidiaSparkPersonaPlexBridge.cs:14-16`; route mapping at `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs:15-56`.
- **Files.** New `software/nvidia/spark/Internal/SparkHostSeams.cs`; edit `software/nvidia/spark/Internal/NvidiaSparkClusterService.cs`, `software/nvidia/spark/Internal/NvidiaSparkPersonaPlexBridge.cs`, `software/nvidia/spark/NvidiaSparkSoftware.cs`; new test host and facts under `software/nvidia/spark/Specs/`.
- **Done when.** The six existing facts are still there and unchanged in meaning. A new fact calls `/cluster/health` on the test host with a fake runner and a fake memory reader and gets the fake numbers back. The fakes record their calls, and a fact shows that no test in the package starts a process, reads `/proc` or calls a real engine. A search finds `Process.Start` only in the real runner.
- **Size.** M.
- **Depends on.** Nothing.

### F1. Bench tool, prompts and result format

- **What.** A file-based C# app, in the same style as `intochat.cs` at the repository root, because the Spark path was made free of Python on purpose. It runs the matrix and writes the result folder described in the protocol.
  - Matrix: five prompt kinds (short prose, long prose of about 6,000 tokens in, code writing, code editing, a tool call) at 1, 2 and 4 streams; one warm-up and five measured runs per cell; 512 output tokens at most; a fixed seed; streaming with usage.
  - Two passes: one at temperature 0, one with the sampling settings the desktop's chat turn sends. The builder reads those from the turn pipeline; if the desktop sends none, the pass sends none and the engine default applies. The values used are written to `config.json`.
  - Prefix caching is on (fact 16), so each measured run puts a fresh random marker at the start of the prompt. That gives a cold time to first token. One cached run of the long prompt is kept and reported separately.
  - Per request: time to first token, completion tokens from the usage block (the deleted script guessed tokens from characters), decode tokens per second (tokens divided by wall time less time to first token), wall tokens per second, status.
  - No random-token prompts: public data shows acceptance near 10% on random text and 58 to 88% on real text (source 6).
  - Before and after each cell it reads engine counters and memory from the gateway. The engine listens on the loopback address only, so the gateway gains: an engine block (speculative counters, running and waiting requests, KV cache use, read from the engine's metrics page), swap-in and swap-out rates and memory pressure for both nodes, and the image digest and engine version. These are additive fields. F7 later serves them from its cache.
  - The contention rule from the protocol: the tool reads the status before and after each cell and marks the cell if another caller was active. After F11 it sends the device label `bench`. It gets no way around the queue.
  - `config.json` is written from a fixed list of keys.
- **Reuse.** Usage and time-to-first-token parsing at `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs:371-425`; `ParseMemInfo` at `software/nvidia/spark/Internal/NvidiaSparkClusterService.cs:35-62`; the metrics snapshot at `software/nvidia/spark/Internal/NvidiaSparkMetrics.cs:31-81`; the deleted script as a record of what was measured before (`git show d725ffd3f8:deploy/pgx/bench.sh`).
- **Files.** New `eng/spark/bench/bench.cs`, `eng/spark/bench/prompts/*`, `eng/spark/bench/quality/*`; new `docs/reports/spark-results/README.md`; edit `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs`, `software/nvidia/spark/Internal/NvidiaSparkClusterService.cs`, `software/nvidia/spark/Internal/NvidiaSparkJsonContext.cs`, `software/nvidia/spark/Specs/NvidiaSparkFacts.cs`.
- **Done when.** A fact parses a recorded Prometheus sample into the engine block. A fact feeds the `config.json` writer a rendered compose text that contains a token and an address, and the file it writes contains neither. A fact regenerates `summary.md` from a recorded `runs.jsonl` and gets the same table. With a person and a Mac on the LAN, after F2a: running the tool writes a result folder, and two baseline runs in a row differ by under 5% in median single-stream tokens per second. If they differ by more, the cause is found before any trial starts.
- **Size.** L (raised from M by the review: it is a tool, prompts, a metrics parser, a new engine block and new memory readings for the worker).
- **Depends on.** F1a. F2a for the check on the box.

### F2a. Interim way to put a gateway build on the head node

Added by the review. F1 and F6 to F9 change the gateway, and until F18 the only way onto the box is a hand-published binary (fact 15).

- **What.** A short written procedure: publish a self-contained linux-arm64 kernel from a named commit on `master` with the same publish line the release job uses; copy it to the head node into a folder named by version; keep the previous folder; switch; restart the unit; check the health route; roll back by switching back. It says who runs it: a person with shell access, after a gateway pull request merges. The commit in use is written down each time. F18's update script replaces this procedure.
- **Reuse.** The publish line at `.github/workflows/_release-packages.yaml:46-48`; the unit's current start line at `eng/spark/intochat-spark.service:12-13`.
- **Files.** `eng/spark/README.md` (a section "Interim deploy").
- **Done when.** A person follows the section once and the health route on the head node shows the fields F1 added. The same person rolls back and forward once. The commit deployed is noted in the results folder. Needs a person with shell access.
- **Size.** S.
- **Depends on.** F2.

### F6. One model table

- **What.** One table maps an id and its aliases to a backend, its capabilities, its context length and its label. The model list, routing, the output-token clamp and the accelerator's "supports" check all read it.
  - The table holds every id the current desktop can send, including the fallback ids it uses when discovery returns nothing (`software/intochat/assistant/Internal/Providers/IntoChatClusterDiscovery.cs:196-200`, `:302`). `intochat/auto` stays an alias.
  - **Unknown id.** After a compatibility period the answer is 404 in the OpenAI error shape with the list of valid ids. During the period (one week from first deploy, a setting) an unknown id is routed as today, logged and flagged on its metrics row. Desktops that have not updated keep their current behaviour for that week.
  - **Image with a model that has no vision.** For `intochat/auto` the gateway keeps choosing Muse and names the chosen model in a response header and on the metrics row. For an explicit id without vision the answer is 400 with a sentence that names `intochat/vision`. During the compatibility period that case is routed as today and flagged.
  - **Context length.** Read from the engines at status refresh, with the option as fallback, so the number is no longer typed in two places. The model list returns it as an additive field.
  - **A prompt that cannot fit.** The gateway answers 400 in the OpenAI error shape with the limit in the message and does not pass the request to the engine.
  - **Desktop.** The reported context goes into the route's context value as well as the label. That value is the context size per model that step C-A9 (M2) trims a long chat against, or tells the person about. F6 supplies the value and builds no trimming. The "1M" labels in the cluster mode list go. The SDK model cards describe a model's native context and are not changed.
- **Reuse.** The clamp already takes the limit as a parameter: `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs:310-349`. The model list is built at `software/nvidia/spark/Internal/NvidiaSparkClusterService.cs:118-149`. The accelerator's check is at `software/nvidia/spark/Internal/NvidiaSparkAccelerator.cs:40-50`. The desktop label site is `software/intochat/assistant/Internal/Providers/IntoChatClusterDiscovery.cs:205-276`; the route's minimum context is at `software/intochat/assistant/Internal/ModelRegistry.cs:134-138`.
- **Files.** New `software/nvidia/spark/Internal/SparkModelCatalog.cs`; edit `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs`, `software/nvidia/spark/Internal/NvidiaSparkClusterService.cs`, `software/nvidia/spark/Internal/NvidiaSparkAccelerator.cs`, `software/nvidia/spark/Internal/NvidiaSparkJsonContext.cs`, `software/nvidia/spark/NvidiaSparkOptions.cs`; `software/intochat/assistant/Internal/Providers/IntoChatClusterDiscovery.cs`; `software/intochat/assistant/Internal/ModelRegistry.cs`; `software/intochat/assistant/Specs/ModelFabricAndSparkRoutingFacts.cs`.
- **Done when.** Facts on the test host: an unknown id is routed and flagged during the period and gets 404 with the valid ids after it; an image with an explicit non-vision id gets 400 after the period; an image with `intochat/auto` reaches Muse and the response names the chosen model; a Muse request is clamped against 8,192 and a DeepSeek request against the value the fake engine reports; a prompt longer than the model's context gets 400 with the limit. Desktop facts: the mode list shows the reported context; the route's context value equals it; the cluster route is still chosen for a default turn when the engine reports 12,288. A search finds no "1M" in the cluster mode labels of `software/intochat/assistant/Internal/Providers/IntoChatClusterDiscovery.cs`.
- **Size.** M.
- **Depends on.** F1a. The edits in `software/intochat/assistant/Internal/Providers/IntoChatClusterDiscovery.cs`, `software/intochat/assistant/Internal/ModelRegistry.cs` and the assistant specs are made by F on top of C's latest wave and reviewed by C's lane.

### F7. Truthful status and a responder that answers at once

DESIGN.md 6.9 gives F the hardening of the existing UDP path, with a cluster id and a name in the beacon. E's discovery by peer id replaces that path at step E9.

- **What.**
  - A status cache, refreshed in the background every few seconds: the engine probes, the worker memory read, context lengths, image digests, engine version, gateway version. The health route, the model list, the UDP beacon and a new `/cluster/status` route all read the cache. No request and no datagram starts a probe.
  - A state per backend: loaded, on demand, starting, down, not configured. The summary is a sentence such as "DeepSeek loaded, Muse on demand, voice loaded, images on demand". The status is "ok" only when the chat engine is loaded. The image backend's state checks that the image tool and its model exist where the job will run. The fixed text about two boxes goes.
  - The responder replies from the cache, catches errors per datagram inside its loop, and binds again with a back-off after a socket failure.
  - The beacon and the status gain a cluster name and a random cluster id that is created once and kept under the kernel's home on the box.
  - All wire changes are additive. The existing true-or-false fields keep the meaning "can serve".
- **Reuse.** `GetHealthAsync` and the 15-second worker memory cache at `software/nvidia/spark/Internal/NvidiaSparkClusterService.cs:74-116`, `:318-360`; the responder at `software/nvidia/spark/Internal/NvidiaSparkDiscoveryResponder.cs:15-55`; wire types at `software/nvidia/spark/Internal/NvidiaSparkJsonContext.cs:11-45`.
- **Files.** New `software/nvidia/spark/Internal/SparkStatusCache.cs`; edit `software/nvidia/spark/Internal/NvidiaSparkClusterService.cs`, `software/nvidia/spark/Internal/NvidiaSparkDiscoveryResponder.cs`, `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs`, `software/nvidia/spark/Internal/NvidiaSparkJsonContext.cs`, `software/nvidia/spark/NvidiaSparkSoftware.cs`, `software/nvidia/spark/Specs/NvidiaSparkFacts.cs`.
- **Done when.** Facts: with the Muse container down and its model file present the state is "on demand" and the summary does not count it as loaded; with only voice up the status is something other than "ok"; the responder and the model list each answer in under 50 ms while a fake probe takes 3 s; a socket error on one receive does not end the responder's loop. With a person and a Mac on the LAN: the Mac finds the cluster inside 650 ms, and the pull request states whether macOS asked for Local Network access (fact 25). The usage text is added by step B8, which is in M2. If a packaged build cannot broadcast before B8 lands, this check is made in M1 with an app started with `--dev` and repeated on a packaged build after B8. The 50 ms is a limit in a test with fakes, and the 650 ms is the desktop's existing wait window (fact 5); neither is a promised speed.
- **Size.** M.
- **Depends on.** F1a.

### F8. Muse and image lifecycle: nothing in flight gets killed

- **What.**
  - Count active Muse requests: up when the proxy starts, down when the stream ends. The idle stop timer starts when the count reaches zero.
  - An image job waits, with a limit, for the count to reach zero before it stops Muse. A new Muse start waits while an image runs.
  - The container name and the model paths come from options; the literals go.
  - An image job that times out is recorded as a 504 metrics row.
  - The desktop's default image size becomes 512 by 512, the only size the report has measured (the desktop asks for 1024 by 1024 today). F3 may raise it after measuring the larger size.
- **Reuse.** The Muse lock and idle timer at `software/nvidia/spark/Internal/NvidiaSparkClusterService.cs:23`, `:362-388`; the image path at `:209-266`; the literals at `:219-222`, `:239`, `:381`, `:392`; the metrics rows at `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs:221-263`; the desktop default at `software/intochat/assistant/Internal/ModelFabric.cs:200`. These two locks become the "exclusive group" of F12.
- **Files.** `software/nvidia/spark/Internal/NvidiaSparkClusterService.cs`; `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs`; `software/nvidia/spark/NvidiaSparkOptions.cs`; `software/intochat/assistant/Internal/ModelFabric.cs`; `software/nvidia/spark/Specs/NvidiaSparkFacts.cs`.
- **Done when.** Facts with the fake runner and clock: an image request during an active Muse stream waits and the stream completes; a stream longer than the idle timeout is not cut; an image job that times out leaves a 504 row. With a person on the LAN: an image of the default size completes from the desktop.
- **Size.** M (raised from S by the review).
- **Depends on.** F1a. The edit in `software/intochat/assistant/Internal/ModelFabric.cs` is made by F on top of C's latest wave and reviewed by C's lane.

### F9. Remove the second chat path

- **What.** The review showed that moving the proxy code into a shared router is a larger job than it looked: the proxy handles raw HTTP and JSON, and the accelerator must return a chat client that takes messages, tools and streaming. So the step takes the cheaper correct route.
  - First check whether anything chats through the Spark runtime on the headless box. If nothing does, delete the chat registration.
  - Otherwise point the accelerator at the gateway's own loopback address with the standard OpenAI chat client, so its requests pass the model table, the clamp, the queue and the metrics like any caller.
  - Either way delete the direct client and its wire records.
  - Delete the two settings fields that nothing reads, and their contributor.
- **Reuse.** Registrations at `software/nvidia/spark/NvidiaSparkSoftware.cs:64-75`; the direct client at `software/nvidia/spark/Internal/NvidiaSparkAccelerator.cs:52-115`; its wire records at `software/nvidia/spark/Internal/NvidiaSparkJsonContext.cs:91-95`, `:106-107`; the settings contributor at `software/nvidia/spark/Internal/NvidiaSparkAccelerator.cs:117-128`; the consumer at `software/intochat/assistant/Internal/Providers/IRuntimeClientFactory.cs`.
- **Files.** `software/nvidia/spark/Internal/NvidiaSparkAccelerator.cs`; `software/nvidia/spark/Internal/NvidiaSparkJsonContext.cs`; `software/nvidia/spark/NvidiaSparkSoftware.cs`; `software/nvidia/spark/Specs/NvidiaSparkFacts.cs`.
- **Done when.** A search shows one place that posts chat to the engine: the gateway route. If the chat registration is kept, a fact shows an accelerator chat for `intochat/vision` reaches Muse through the gateway and appears in metrics. If it is deleted, a fact shows the kernel in host mode registers no chat client for the Spark runtime and the accelerator's probe still reports health. A fact over the registered settings contributors finds no field of this package.
- **Size.** S (stays S only because of the cheaper route; the review sized the original M).
- **Depends on.** F6.

### F10. Desktop: confirm a discovered cluster before use

DESIGN.md 6.9 gives F the hardening of the existing UDP path: F7 on the cluster's side, this step on the desktop's. E's discovery by peer id replaces the path at step E9. Until then this step makes the desktop confirm a found cluster before it uses it. The step is in M1 (DESIGN.md sections 8 and 15), so that the first pre-release (step A16a) asks before it uses a found cluster.

- **What.**
  - A cluster found by broadcast is a candidate. It is shown once in Settings and in onboarding as `Cluster <name> found at <address>: use it`. Nothing is sent to it until the person confirms.
  - The rule is enforced inside the store's resolve methods, so chat, image and both voice clients obey it without their own checks. Candidates are kept in a separate record from the confirmed one.
  - The saved record gains the cluster id, the name and a confirmed flag, as additive fields. A record written before this change has no flag and counts as confirmed. An address the person typed counts as confirmed.
  - All replies in the wait window are collected. If more than one cluster answers, none is offered for one click and the person types the address. There is no picker.
  - If the confirmed address stops answering, or answers with a different cluster id, Settings says the cluster is unreachable. A cluster found at a new address is a new candidate and needs one more click, even with the same cluster id, because the id travels in clear and can be replayed.
  - A failed discovery is remembered for 60 s, so each call does not wait 650 ms again.
  - Confirmation proves nothing about identity. Proof comes with pairing (F15).
- **Reuse.** The state file, `Save`, the resolve methods and `DiscoverLanAsync` in `sdk/IntoChat.Sdk.AI/Registry/SparkClusterStore.cs:66-135`, `:160-211`; `IntoChatClusterDiscovery.DiscoverAsync` with its 15-second cache at `software/intochat/assistant/Internal/Providers/IntoChatClusterDiscovery.cs:29-64`; the typed address path at `software/intochat/assistant/Internal/ModelRegistry.cs:280-302`, `:362-365`; the address row in `software/intochat/settings/Internal/Panes/AiProvidersScreen.cs:506-511`; onboarding in `software/intochat/settings/Internal/Panes/OnboardingScreen.cs` and `software/intochat/settings/Internal/Panes/OnboardingViewBuilder.cs`.
- **Files.** `sdk/IntoChat.Sdk.AI/Registry/SparkClusterStore.cs` and its JSON context; `software/intochat/assistant/Internal/Providers/IntoChatClusterDiscovery.cs`; `software/intochat/assistant/Internal/ModelRegistry.cs`; `software/intochat/settings/Internal/Panes/AiProvidersScreen.cs`; `software/intochat/settings/Internal/Panes/OnboardingScreen.cs`; `software/intochat/settings/Internal/Panes/OnboardingViewBuilder.cs`; `software/intochat/assistant/Specs/ModelFabricAndSparkRoutingFacts.cs`.
- **Done when.** Facts: a reply from a fake responder is stored as a candidate and the store's endpoint and voice resolve methods return nothing until it is confirmed; a file without the flag resolves as before; a typed address resolves at once; with two fake responders neither is offered for one click; after an address change the new address is a candidate that needs confirmation even with the same cluster id; there is no second broadcast wait within 60 s of a miss.
- **Size.** M. The review sized the full step L; the automatic re-bind, the picker and a broadcast per network interface are cut (see the findings table).
- **Depends on.** F7. Step C-S1 (M1): the rows in Settings and onboarding are added through C's pane structure. Every edit of this step in the assistant and settings packages is made by F on top of C's latest wave and reviewed by C's lane.

### F2b. Trial plumbing: engine command from variables, trial files, restart script

Added by the review. A Compose override replaces the whole command (source 8), so "one override file that changes one thing" cannot be checked, and restarts depend on timing (fact 16).

- **What.**
  - The engine command in compose is built from variables: speculative arguments, context length, memory share, parallel sequences, KV cache type, model folder. Every variable has a default equal to today's value. So both files render with no env file, and the gateway's own compose call (fact 17) keeps its current behaviour until F16 passes an env file.
  - The speculative config is JSON inside a shell string. It is passed in a way that needs no quoting by hand.
  - The fixed 8-second sleep becomes a wait, with a limit, until the worker has joined.
  - One env file per trial under `eng/spark/trials/`, and `eng/spark/trials/adopted.env` for the adopted state.
  - The restart script from the protocol.
- **Reuse.** The command at `eng/spark/docker-compose.pgx1.yml:78-102`; the worker's command at `eng/spark/docker-compose.pgx2.yml:41-44`; the variable-with-default pattern at `eng/spark/docker-compose.pgx1.yml:40`.
- **Files.** `eng/spark/docker-compose.pgx1.yml`; `eng/spark/docker-compose.pgx2.yml`; new `eng/spark/trials/adopted.env`, `eng/spark/trials/README.md`; new `eng/spark/restart-engine.sh`.
- **Done when.** A CI step renders both compose files with no env file, and the engine's flag list equals a recorded copy of today's list, flag for flag. Rendering with a sample trial file changes exactly one flag. A check refuses a trial file that differs from `eng/spark/trials/adopted.env` in more than one variable. With a person on the box: the restart script brings the engine back with today's flags; the result folder holds the flag list and the KV capacity line; an on-demand Muse start through the gateway completes afterwards.
- **Size.** M.
- **Depends on.** F2, F2a.

### F3. Memory baseline and the memory rule

- **What.** There is no memory snapshot for today's flags; the report predates the change of the memory share.
  - Measure on both nodes: DeepSeek alone; with voice idle; with voice in a call; with Muse loaded; the image job's peak at 512 and at 1024.
  - Record lowest available memory, swap used, swap-in and swap-out rates, memory pressure, memory per process, and the engine's KV capacity line. Swap in use is harmless; swap activity during decoding is the thing to catch.
  - Record which free-memory figure predicts a failed start on this hardware (source 9), and at what level.
  - Time the voice engine's cold start, and its first audio after 30 minutes idle.
  - Then set the memory rule from the protocol: a need per on-demand backend, checked only when that backend starts and only on its node. A refused start answers 503 in the OpenAI error shape with the code `insufficient_memory` and a plain reason.
  - Muse stays on demand. The image job stays per request. Whether voice stays loaded follows from this step's cold-start figure (DESIGN.md section 10, decision 12): on demand if a cold start takes 20 s or less, otherwise loaded. F3a builds the on-demand case.
- **Reuse.** Memory is already read for both nodes (`software/nvidia/spark/Internal/NvidiaSparkClusterService.cs:64-72`, `:318-360`) and nothing acts on it. The two start paths are the Muse start at `:151-207` and the image path at `:209-266`. The seams from F1a make the check testable.
- **Files.** `software/nvidia/spark/NvidiaSparkOptions.cs`; `software/nvidia/spark/Internal/NvidiaSparkClusterService.cs`; `software/nvidia/spark/Specs/NvidiaSparkFacts.cs`; `docs/reports/spark-results/<date>-M0-memory/`.
- **Done when.** With a person on the boxes: a memory table for today's flags is in the results; it states the voice cold-start time, the memory voice frees, and which case of the 20 s rule applies; in steady state a ten-minute four-stream run shows zero swap-in and swap-out on both nodes, or the results name the service that causes it. Facts: a Muse start is refused with 503 `insufficient_memory` when the fake free memory on the head node is under Muse's need; the same start is allowed when only the worker is low.
- **Size.** M.
- **Depends on.** F1, F1a, F2, F2b.

### F3a. Voice on demand (only if F3 measures a cold start of 20 s or less)

Added by the review: the choice "voice loaded or on demand" had no step behind its second answer. DESIGN.md section 10, decision 12, now settles the choice by a rule, unless the owner objects: on demand if a cold start takes 20 s or less, otherwise voice stays loaded.

- **What.** Built only if F3 measures a voice cold start of 20 s or less. It is a third lifecycle: the gateway starts and stops the voice unit on the worker over the existing ssh path, with permission limited to that one unit; an idle stop when no call is active; the voice route holds the caller in a "starting" state and then connects; the status shows voice as "on demand" or "starting"; the memory rule is checked on the worker.
- **Reuse.** The ssh path used for the worker memory read at `software/nvidia/spark/Internal/NvidiaSparkClusterService.cs:340-344`; the Muse start-and-wait pattern at `:151-207`; the voice route at `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs:266-291`; the process runner from F1a; the voice unit file from F17.
- **Files.** `software/nvidia/spark/Internal/NvidiaSparkClusterService.cs`; `software/nvidia/spark/Internal/NvidiaSparkPersonaPlexBridge.cs`; `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs`; `software/nvidia/spark/NvidiaSparkOptions.cs`; `software/nvidia/spark/Specs/NvidiaSparkFacts.cs`; `eng/spark/README.md`.
- **Done when.** Facts with the fake runner: a first call with the unit stopped causes exactly one start and connects once the fake engine is ready; the idle stop happens only when no call is active; a start under the memory need answers 503. With a person on the boxes: a first call connects within the cold-start time F3 measured plus a stated margin, and the memory freed on the worker while idle matches F3's figure within 1 GiB. If F3 measures more than 20 s, or the owner objects to the rule, voice stays loaded, this step is not built and the final report says so.
- **Size.** M.
- **Depends on.** F3's measurement; F17 for the unit file; F18a for the limited permission.

### F4. Speculative decoding trials T1 to T5

- **What.** Run T1 to T5 from the protocol, in order, under its rules, stop rules and quality check. T2 adds only the built-in head with one token. It is kept apart from expert parallel and from 16 parallel sequences; the earlier commit mixed all three (fact 19), which is why its result cannot be read.
- **Reuse.** The bench tool (F1), the trial files and restart script (F2b), the memory rule (F3), the engine counters named in source 5.
- **Files.** New `eng/spark/trials/T1..T5-*.env`; `docs/reports/spark-results/<date>-T*/`; on adoption `eng/spark/trials/adopted.env` and the defaults in `eng/spark/docker-compose.pgx1.yml`.
- **Done when.** Every trial that ran has a result folder. The report has one table with, per trial: tokens per second at 1, 2 and 4 streams, time to first token cold and cached, acceptance rate, mean acceptance length, lowest free memory per node, the quality check result and a verdict. The end-of-day baseline of each trial day is in the results. The adopted flags are the compose defaults on `master` and equal `eng/spark/trials/adopted.env`. The "0/358" cell is either reproduced with a log or replaced by the measured figure. Needs a person with shell access and quiet windows.
- **Size.** L.
- **Depends on.** F1, F2, F2b, F3.

### F4a. Fused-draft checkpoint trial T6 (only with owner approval)

Split out of F4 by the review. The default run leaves it out.

- **What.** The public two-Spark runs used a memory share of 0.8. Read from the report and compose: that is about 12 GiB more per node than today. On the head node about 13.6 GiB would stay free, and Muse needs about 20 GiB, so the only vision model stops fitting and images become marginal. On the worker the share plus what is loaded today exceeds the node's memory, so voice cannot stay loaded. So the adopt rule cannot be met by T6 without giving something up.
  - Before any download the owner is asked the question in those words (see "Decisions for the owner").
  - The trial runs only if the owner accepts the cost, or if a start at a memory share of 0.71 to 0.74 is shown to come up.
  - It needs engine version 0.25 or later in the image, about 170 GB of disk per node, and possibly a patched or nightly image. A trial file for T6 may change the model folder, the method and the image together; that exception is written in the trial's folder.
  - The owner's switch rule applies on top of the adopt rule: at least 30% faster single stream.
- **Reuse.** As F4.
- **Files.** New `eng/spark/trials/T6-*.env`; `docs/reports/spark-results/<date>-T6-*/`; `eng/spark/models.manifest.json` if adopted.
- **Done when.** Either the owner's "no" is recorded in the report and no download happened; or each T6 variant that ran has a result folder, the report states what stopped fitting in memory at the share used, and the checkpoint is adopted only if the owner's rule and the adopt rule are both met.
- **Size.** L.
- **Depends on.** F4; the owner's approval; F3a if voice must go on demand.

### F5. KV cache type, context 16,384, and a report rebuilt from results

- **What.** With the adopted speculative setting, run T8 and, if time allows, T7 and T9. Then rewrite the benchmark report so every figure cites a result folder, and fix the texts of this workstream that are no longer true: the package description (fact 21) and the unit name in the report. The earlier plan's line about 16,384 (fact 21) is a document outside this workstream: if 16,384 was not adopted, the correction is sent to step A15 (DESIGN.md 6.9). The rewritten report holds no address, user name or home path.
- **Reuse.** The existing report as the structure to rebuild; its failing case at line 78 (a 4,097-token prompt with 8,192 output tokens against a limit of 12,288) as the regression check.
- **Files.** New `eng/spark/trials/T7..T9-*.env`; `eng/spark/docker-compose.pgx1.yml`; `docs/reports/pgx-cluster-400-e2e-benchmark-report.md`; `software/nvidia/spark/NvidiaSparkSoftware.cs:25`; `software/nvidia/spark/package.manifest.json:8`.
- **Done when.** No number in the report lacks a result folder. The case from report line 78 either succeeds or is answered with the clear 400 from F6. A search of `software/nvidia/spark` and of the report finds no "MTP" claim that the adopted configuration does not back. The correction for the earlier plan is on A15's list, or the pull request states that none is needed. The guard test from F16 covers the report.
- **Size.** M.
- **Depends on.** F4.

### F11. Caller seam on every gateway route, with the LAN rule

- **What.** One resolver that every route calls. It returns the caller: device id, display name, and how that was established (loopback, LAN with a label, LAN without a label; F15 adds "paired peer"). There is no person id and the brain id is never read (DESIGN.md 6.2).
  - **LAN rule.** The source address must be inside a configured list of client networks. The default in code is the box's own LAN subnet and loopback. The third-party VPN's range is no longer a default in code. It is a visible entry in the site configuration (DESIGN.md 6.11): one line in the client-network list that a person can read and remove. On the existing cluster that entry is switched on, so nothing that is reachable today stops being reachable. Until F18 moves the cluster to the site file, the first deploy of this step (by the procedure of F2a) sets the client-network list, with the VPN range in it, in the unit's environment on the box. F18 then writes the same entry, switched on, into the site file, and F15a removes it. A request with no address is refused.
  - **Label.** The device id travels in one ASCII request header. The display name travels percent-encoded in a second header, because HTTP clients refuse non-ASCII header values. The gateway decodes it, caps its length and strips control characters. These are labels and prove nothing, and the cluster card says so.
  - **Callers without a label** (desktops that have not updated, command-line tools) are accepted as `unknown device at <address>` and keyed by their address. Fairness and usage therefore separate machines even before F11a.
  - Metrics reset and anything administrative become loopback only. A loopback caller is a process on the box, which DESIGN.md 6.6 treats as an agent and not as the person. None of these routes is a person-only action, so no presence check is added here.
  - The resolver is the only place in the package that reads a caller's address. Step E4a's list of address-trust sites names it in place of the old check, and F15a removes its LAN part.
- **Reuse.** `IsPrivateOrLoopback` at `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs:58-74` is replaced, and each of its seven call sites (`:26`, `:34`, `:41`, `:48`, `:88`, `:197`, `:272`) calls the resolver. Its fact at `software/nvidia/spark/Specs/NvidiaSparkFacts.cs:58-78` is rewritten. The test host from F1a.
- **Files.** New `software/nvidia/spark/Internal/SparkCaller.cs`; edit `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs`, `software/nvidia/spark/NvidiaSparkOptions.cs`, `software/nvidia/spark/Specs/NvidiaSparkFacts.cs`; `eng/spark/README.md` (the "Interim deploy" section gains the client-network line).
- **Done when.** Facts: no address gives 401; an address outside the list gives 401; an address in the VPN range is accepted when the range is in the configured list and gives 401 when it is not; a LAN caller without headers is accepted and labelled "unknown device" with its address; device id and decoded name appear on the metrics row; a display name in a non-Latin script survives the round trip; a metrics reset from a LAN address is refused and from loopback is accepted. A search finds no VPN range in the package's non-test sources. The "Interim deploy" section of `eng/spark/README.md` names the client-network setting and says that on the existing cluster it carries the VPN range until F18 writes the site file.
- **Size.** M.
- **Depends on.** F1a. F2a for the interim deploy section.

### F11a. Desktop sends the device label

Added by the review's blocker: the desktop had no unique source for a caller label, because every install is `owner` (fact 13). DESIGN.md 6.2 gives that source to workstream E: step E2 creates the device id and the display name, and E2 is in M1. This step only sends them.

- **What.** One handler on the desktop's inference HTTP client adds the two headers. That covers chat, images and the model list. The two voice WebSocket clients set the same headers. The values are the device id and display name from E2. The brain id is never sent. The handler adds the headers only when the request goes to the confirmed cluster address: the same HTTP client is also used with a cloud address as its default, and the label must never be sent there.
- **Reuse.** The handler chain on the inference client at `software/intochat/assistant/AssistantSoftware.cs:114-121`; the voice sockets at `software/intochat/calls/Internal/CallsVoiceAndEndpoints.cs:647-658` and in `software/intochat/perception/Internal/PersonaPlexVoiceBackend.cs`; the confirmed record from F10.
- **Files.** `software/intochat/assistant/AssistantSoftware.cs` and one small handler beside it; `software/intochat/calls/Internal/CallsVoiceAndEndpoints.cs`; `software/intochat/perception/Internal/PersonaPlexVoiceBackend.cs`; facts under `software/intochat/assistant/Specs/` and `software/intochat/calls/Specs/`.
- **Done when.** Facts: chat, image and model-list requests to the confirmed cluster carry both headers; both voice sockets carry them; a request to any other host carries neither; two test installs with separate homes send different device ids, and no header carries a brain id. With two machines on the LAN: the cluster card (F14) shows two names.
- **Size.** S.
- **Depends on.** F11; F10 for the confirmed record; step E2 (M1) for the device id and the display name, in a form a software package on the desktop can read. If E2 slips out of M1, desktops appear as `unknown device at <address>` until it lands, and the queue and usage still separate machines by address. The edit in `software/intochat/assistant/AssistantSoftware.cs` and the handler beside it are made by F on top of C's latest wave and reviewed by C's lane.

### F12. Admission and a fair queue across chat, image and voice

- **What.** One in-process class in the gateway. It is a plain class: no grain and no v2 primitive.
  - **Lanes.** DeepSeek chat, with a capacity read from an option that the site settings file fills with the same value the engine gets (default 4, today's value). Muse chat, 1. Image, 1. Voice, 1. Muse chat and image are one exclusive group on the head node because both do not fit in memory.
  - **Rules.** The next free slot goes to the waiting caller with the fewest running requests; ties go to whoever waited longest. When more than one caller was active in the last ten minutes, each may hold at most capacity minus one, so one slot is always left for someone else. A caller alone gets every slot.
  - **Bounds.** At most eight waiting per caller. Chat waits up to 45 s, a setting that cannot be put above 60 s, so that it stays under the desktop's 120 s limit (fact 11) and under the chat library's own network timeout, which the builder confirms in the library source. Image waits up to 300 s; the desktop's inference client has no client timeout (`sdk/IntoChat.Sdk.Connectors/Http/SoftwareHttpClientExtensions.cs:200-202`). Beyond a bound the answer is 429 in the OpenAI error shape with the code `cluster_busy`, a Retry-After header and a sentence naming who holds the slots.
  - A client that disconnects leaves the queue.
  - The memory rule from F3 is checked when an on-demand backend must start.
  - **Voice** has no queue. A second device gets 409 `voice_busy` before the socket is upgraded, with the holder's device id in a response header; the holder's name and the call length are in `/cluster/status`. The same device connecting again replaces its own session, which keeps the reconnect fix the cancel code was written for. The cluster-wide "a new call cancels the running call" behaviour is deleted.
  - While in the bridge file, the reflection-style type lookup at line 207 is replaced with the generated type info.
  - The bench tool is an ordinary caller with the label `bench`.
- **Reuse.** The image lock and Muse lock at `software/nvidia/spark/Internal/NvidiaSparkClusterService.cs:23-24` are absorbed. The voice gate at `software/nvidia/spark/Internal/NvidiaSparkPersonaPlexBridge.cs:14-47`, made an instance in F1a. The chat proxy at `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs:76-188`. The clock is already passed in.
- **Files.** New `software/nvidia/spark/Internal/SparkAdmission.cs`; edit `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs`, `software/nvidia/spark/Internal/NvidiaSparkClusterService.cs`, `software/nvidia/spark/Internal/NvidiaSparkPersonaPlexBridge.cs`, `software/nvidia/spark/NvidiaSparkOptions.cs`, `software/nvidia/spark/Internal/NvidiaSparkJsonContext.cs`, `software/nvidia/spark/Specs/NvidiaSparkFacts.cs`.
- **Done when.** Facts with the fake clock: caller A with six waiting and caller B with one, B is served next; A alone holds every slot; the minus-one cap applies once B was active within ten minutes and lifts after; a ninth waiting request and a wait past the bound both get 429 `cluster_busy` in the OpenAI error shape with Retry-After and the holders' names; the options validator refuses a chat wait above 60 s; a caller that disconnects while waiting frees its place; a second voice device gets 409 with the holder header and the first call's socket stays open; the same device connecting again replaces its own session; an image waits for a running Muse chat; two callers without labels from different addresses count as two callers.
- **Size.** L.
- **Depends on.** F8, F9, F11. F3 for the memory needs (until then the check is off).

### F12a. Desktop shows a busy answer once

Split out by the review. As the pipeline stands (fact 11), a `cluster_busy` answer would be retried twice, the sentence would never reach the person, and a busy cluster could open the circuit breaker for all chat.

- **What.**
  - In the desktop's pipeline for the cluster, a 429 with the code `cluster_busy` and a 503 with the code `insufficient_memory` are neither retried nor counted by the circuit breaker. Other 429 and 5xx answers keep today's handling.
  - The gateway's sentence is shown once in the turn, as it is. There is no silent move to a cloud provider (DESIGN.md section 10, decision 8).
  - Both voice clients set `CollectHttpResponseDetails`, read the 409 status, then read the holder and the call length from `/cluster/status`. The person sees `voice in use by <name>, <minutes>`.
- **Reuse.** The pipeline at `software/intochat/assistant/Internal/Providers/ProviderHttpClients.cs:113-139` and its use for the cluster client at `:570-577`; the streamed first-update wait at `:689-713`; the message mapping in `software/intochat/assistant/Internal/TurnPipeline.cs`; the voice clients at `software/intochat/calls/Internal/CallsVoiceAndEndpoints.cs:647-658` and in `software/intochat/perception/Internal/PersonaPlexVoiceBackend.cs`; the existing "unavailable" text path for voice at `software/intochat/calls/Internal/CallsVoiceAndEndpoints.cs:596-605`.
- **Files.** `software/intochat/assistant/Internal/Providers/ProviderHttpClients.cs`; `software/intochat/assistant/Internal/TurnPipeline.cs`; `software/intochat/calls/Internal/CallsVoiceAndEndpoints.cs`; `software/intochat/perception/Internal/PersonaPlexVoiceBackend.cs`; the assistant and calls specs.
- **Done when.** Facts: a fake gateway that answers 429 `cluster_busy` is called exactly once per turn, and the breaker is still closed after ten such answers; the turn shows the gateway's sentence; the same for 503 `insufficient_memory`; a plain 503 is still retried as today; a 409 on the voice socket sets the call's state to "in use by" the holder and no exception escapes. With two machines: the second caller sees the busy message while the first call continues.
- **Size.** M.
- **Depends on.** F12. The two assistant files are in C's lane: F makes the edits on top of C wave 2's changes to those files, and C's lane reviews them. Step D5 (Calls) for the place where the voice message shows.

### F13. Use per device, kept on the cluster across restarts

Reduced by the review, then changed by DESIGN.md 6.10: the totals are daily and are kept in the cluster kernel's state store.

- **What.**
  - Each metrics row gains the device id, the display name, the lane, the time spent waiting and the unknown-model flag.
  - A total per device and per day is kept apart from the 2,000-row ring, so it does not drop when the ring rolls: requests, prompt and completion tokens, engine seconds, images, voice seconds. The key is the caller key of F11: the device id, or the address for a caller without a label. Days are counted in UTC from the injected clock.
  - The daily totals are stored in the cluster kernel's own state store (the SQLite store from step A6), so they are still there after a gateway restart or an update. One small grain in the package holds them; it is the only state this workstream keeps in the store. Writes are batched on a short timer and at shutdown, so no request waits for the store. Days older than a configured number are dropped; the number is an option with a small default that the builder picks (DESIGN.md section 12).
  - The totals are served in `/cluster/status`: today, and the kept days. They hold no prompt text and no tool names. No log of single requests is written to disk.
  - Once rows carry a device label, rows served to a caller outside loopback leave out the tool names.
  - Still cut: the file log of single requests, the `/cluster/usage` route and any cap. Two devices with the same display name are shown as two rows; names are not merged, because before pairing a name proves nothing.
- **Reuse.** `NvidiaSparkMetrics` at `software/nvidia/spark/Internal/NvidiaSparkMetrics.cs:5-82`; the row type at `software/nvidia/spark/Internal/NvidiaSparkJsonContext.cs:54-68`; the status route from F7; the persistent-state pattern a package already uses, as at `software/intochat/settings/Internal/SecureVaultWindowScreen.cs:52`, with `sdk/IntoChat.Sdk.Orleans/InMemoryPersistentState.cs` for facts; the package's contracts in `software/nvidia/spark/Contracts/NvidiaSparkContracts.cs` for the grain's contract; the clock already passed in.
- **Files.** `software/nvidia/spark/Internal/NvidiaSparkMetrics.cs`; one new grain under `software/nvidia/spark/Internal/` and its contract under `software/nvidia/spark/Contracts/`; `software/nvidia/spark/Internal/NvidiaSparkJsonContext.cs`; `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs`; `software/nvidia/spark/NvidiaSparkOptions.cs`; `software/nvidia/spark/NvidiaSparkSoftware.cs`; `software/nvidia/spark/Specs/NvidiaSparkFacts.cs`.
- **Done when.** Facts: the totals of a device for a day equal the sum of that device's rows of that day while the ring has not rolled, and keep counting after 2,500 rows; a request at the turn of a day is counted in one day only; totals written before the test host is stopped are read back after it starts again on the same store; a day older than the kept number is gone after the next write; a response is not delayed while a fake store takes 3 s to write; the stored state and the JSON of a totals object have only the listed keys; rows served to a LAN caller carry no tool names. With a person on the head node, after F18: a total shown before a restart of the unit is still shown after it.
- **Size.** M (DESIGN.md 6.10; it was S after the review's cut).
- **Depends on.** F1a, F7, F11; step A6 for the state store. The check on the box needs F18: until then the unit on the box runs with storage that falls back to memory (fact 15).

### F14. Cluster card in Settings

- **What.** The desktop reads `/cluster/status` into its existing cluster snapshot. The cluster card under Settings, AI and Providers, shows:
  - cluster name and address; the gateway's version;
  - each backend's state in words;
  - chat slots, such as "2 of 4 in use: Device A 1, you 1; 1 waiting (you are next)";
  - voice: "in use by Device A, 12 min" or free; images: idle or running;
  - use per device: today's total and the total over the kept days, from F13. Every member of the team sees every device's totals, and there are no caps (DESIGN.md section 10, decision 12);
  - measured speed: median tokens per second over the last hour from real rows, or "no data";
  - an access line: "LAN only, names are not verified" now; "paired device" after F15.
  - The values are live. A timer that runs only while the screen has observers refreshes the card through `ShowEphemeral`, so a poll does not write grain state (fact 23).
  - The card is a C# `Screen` built with the existing controls and exported tokens, added through workstream C's pane structure (step C-S1, DESIGN.md 6.9).
  - One fixture state for the card (two devices active, one waiting) is added by this step with the helper of step B1, so the picture loop covers it.
  - Whether the existing status pill and row controls cover the card's states (loaded, on demand, starting, down, busy) is checked by this step's own specs. B is not asked to confirm it or to add a variant. A state those controls cannot show is written in words in its row.
  - Left to others: the Mesh Devices screen, which E binds in step E7 and where the cluster appears as a peer row; F never edits that screen. The example address in placeholders (C-S6).
- **Reuse.** The cluster summary already flows into the screen state: `software/intochat/settings/Internal/Panes/AiProvidersScreen.cs:89`, `:496-497`, `:1658-1669`. The snapshot type is at `software/intochat/assistant/Internal/Providers/IntoChatClusterDiscovery.cs:8-16`. `ShowEphemeral` is at `sdk/IntoChat.Sdk.UI/Screens/Screen.cs:59-80`. The existing `StatusPill`, `MetricCard` and row controls.
- **Files.** `software/intochat/assistant/Internal/Providers/IntoChatClusterDiscovery.cs`; `software/intochat/assistant/Internal/ModelRegistry.cs`; `software/intochat/settings/Internal/Panes/AiProvidersScreen.cs`; specs and the fixture under `software/intochat/settings/Specs/`.
- **Done when.** A spec maps a status JSON with two devices to the expected screen state: slots, names, who is waiting, the voice holder, the daily totals, the access line. A spec maps each backend state (loaded, on demand, starting, down) and the busy state to a status pill or a row built from the existing controls. A spec shows the timer does not run with no observer and that a refresh does not save grain state. A live screenshot through the Passenger MCP endpoint, from an app started with `--dev` on a machine on the LAN, shows the card with a second device active. The card says "names are not verified" until F15. No text on the card or in its fixture is a person's name.
- **Size.** M.
- **Depends on.** F7, F12, F13. Step C-S1 (M1) for the pane structure; step B1 (M1) for the fixture helper. F11a for the names the devices send. The edits in the assistant and settings packages are made by F on top of C's latest wave and reviewed by C's lane.

### F16. Neutral defaults, one site settings file, guard test

- **What.**
  - Remove personal values from the code defaults: the user name, paths under a home folder, the worker's address, the fixed Muse file path, the container name. A backend whose values are not set reports "not configured"; it neither crashes nor pretends.
  - All site values live in one env file on the box: head and worker addresses, network interface name, model and cache folders, ssh user, image digests, context length, parallel sequences, public host, client networks (with the third-party VPN's range as a visible entry), the kernel's home. The repository carries only an example with documentation addresses and placeholders.
  - The VPN entry is one line in the example's client-network list, with a comment that says what it is and that F15a removes it (DESIGN.md 6.11). It is no default in code. On the existing cluster F18 writes it switched on.
  - The example also carries the two settings that workstream H's step H1a defines for backups kept on the box: the disk floor and the store folder. F16 writes both lines under the names H's file gives, with a comment that nothing reads them before H1a. H1a is in M4; if it changes a name while it is built, it corrects the line in its own pull request and F's lane reviews that edit.
  - Both compose files take every site value from variables, including the env file path that today points into a home folder.
  - A new option names the site env file. The gateway passes it in its own compose calls (fact 17). The unit loads the same file (F18).
  - A guard test. It is scoped by folder and skips test sources, so it needs no list of personal values inside the test. It fails on a home path literal or a private-range address literal in the package's non-test sources, in `eng/spark` outside the example file, in `docs/reports/spark-results` and in the rewritten report. It fails on a unit file that names a user.
  - A CI step renders both compose files from the example env file alone.
- **Reuse.** The variable-with-default pattern at `eng/spark/docker-compose.pgx1.yml:40`; options binding at `software/nvidia/spark/NvidiaSparkSoftware.cs:46-55`; the existing ratchet tests in `tests/IntoChat.Architecture.Tests.Unit/` as the place and the pattern; the variables F2b introduced.
- **Files.** `software/nvidia/spark/NvidiaSparkOptions.cs`; `software/nvidia/spark/Internal/NvidiaSparkClusterService.cs`; `eng/spark/docker-compose.pgx1.yml`; `eng/spark/docker-compose.pgx2.yml`; new `eng/spark/cluster.env.example`; a new fact in `tests/IntoChat.Architecture.Tests.Unit/`.
- **Done when.** The guard is green, and its own negative case shows it fails when a home path or a private address is put into a guarded file. CI renders both compose files from the example env file. A fact shows the gateway's compose call carries the env file when the option is set. A fact shows that with no site values the kernel starts in host mode and every backend reports "not configured". The example env file holds the VPN entry as a visible line in its client-network list, and the two lines that H1a defines (disk floor, store folder).
- **Size.** M.
- **Depends on.** F2 (the variable names of the env file on the box), F2b; F11 for the client-network option. It does not wait for H1a.

### F17. Services and models in the repository

Reduced by the review: the one-command installer with a dry-run mode is deferred until a second cluster is real.

- **What.** Today the voice service, the build of the image tool, the model files, the cluster env file and the ssh key between the nodes exist only on the boxes. Add:
  - a unit for the voice service;
  - a pinned build recipe for the image tool;
  - a model manifest (source repository, revision, files, sha256, size, licence, target path), so models are fetched and checked and never committed. Which models are in the default set is for the owner to say (DESIGN.md section 10, decision 8);
  - one script that checks the files on a box against the manifest;
  - a runbook: cabling, addressing of the link between the nodes, install by hand step by step, a verify section whose commands can be pasted, update, rollback, how to run the bench, and the repair path that does not depend on IntoChat (DESIGN.md 6.11). It says that the published kernel tarball is a self-contained build without Native AOT (fact 24), that only the head node runs a kernel and has a home folder, and that this home is on the head node's local disk and not on a network file system (step A7 states that limit).
- **Reuse.** The three files in `eng/spark/`; the topology notes in the deleted readme (`git show d725ffd3f8:deploy/pgx/README.md`); the model file names already spelled out at `software/nvidia/spark/Internal/NvidiaSparkClusterService.cs:219-222` and `eng/spark/docker-compose.pgx1.yml:18-20`.
- **Files.** New `eng/spark/models.manifest.json`, `eng/spark/personaplex.service`, `eng/spark/sd-cli.build.sh`, `eng/spark/verify-models.sh`; `eng/spark/README.md`.
- **Done when.** With a person on the boxes: the manifest's hashes match the files on both boxes, and the check script's output is in the results; the voice unit in the repository equals the installed one apart from site values, and the difference is recorded; the runbook's verify section completes on the existing cluster with every step it needed written down. The guard from F16 is green over the new files.
- **Size.** M (was L before the cut).
- **Depends on.** F2, F16.

### F18. The unit that really runs

Step A9 is a pointer to this step (DESIGN.md 6.9). The review split the original step; the service user is F18a, and the Postgres part is dropped (DESIGN.md 6.1). DESIGN.md 6.13 fixes what runs: one bare kernel on the head node, from the linux-arm64 kernel tarball, with no supervisor and no self-update. Step A9a is dropped for that reason.

- **What.**
  - The repository's unit becomes the only one, under one name, on the head node only. The worker node runs no kernel and gets no unit of this kind. The unit loads the site env file. It starts an installed release of the kernel under `/opt`, through a link to the current version.
  - It starts the bare kernel. This settles the two majors that workstream A's review handed to this step. The supervisor's own health wait, which by the code would likely fail with a bind on every interface, never runs, because the supervisor is not started; the basic-credentials sign-in of a headless packaged run is not used either. Self-update under systemd is not attempted, so the unit keeps `Type=simple` and `Restart=on-failure` and needs neither `KillMode=process` nor `Restart=always`.
  - An update script takes a version, downloads that release's linux-arm64 kernel tarball, checks it against the release's checksum file, unpacks it beside the current one, switches the link and restarts. The previous version stays for rollback. A person runs it (DESIGN.md 6.13). Versions on the preview channel can be installed: the first install is from the first pre-release (step A16a), and step A16 later uses the same script for the second.
  - The script ends with a state check: it reads the kernel's status and prints the installed version, the state store's engine, location and durable flag, as step A6 reports them, and the device id from step E2. A16 adds its own check that a setting made before the update is still there.
  - Delete the auto-update words in the description, the commented AppImage line and the release channel line (fact 15). Delete the Qdrant line (`eng/spark/intochat-spark.service:27`); step D3a deletes that package. The mesh line (`eng/spark/intochat-spark.service:24`) stays.
  - **One home.** The unit sets the home in the form the kernel's settings read (`IntoChatOS__Home`), as step A7 defines it. Before switching, a person looks on the head node for where custody, vault and content store sit today and moves them into the one home; the runbook has those lines. The key store from E2 and the peer store from E2a sit under the same home.
  - **Presence file.** The unit sets the setting, named by step E4b, that makes the bare kernel write its presence file under that home, readable only by the user the unit runs as. E7a's commands and every other person-only command on the box are run as that user. From F18a on that user is the service user.
  - **Identity on this launch path.** Step E2's test per launch path covers the paths that exist in M1. This step adds the path of this unit: the bare kernel started by systemd, with the home set as the unit sets it and no supervisor, opens the same custody root and the same key store as any other start on that home. The box then keeps one device id across restarts and updates.
  - **The VPN entry.** When this step moves the existing cluster's values into the site env file, it writes the third-party VPN's range into the client-network list, switched on, so nothing that is reachable today stops being reachable (DESIGN.md 6.11). The interim line that F11's first deploy put in the unit's environment goes. F15a removes the entry.
  - **Durable state.** The two storage lines that suggest durability without giving it are removed. The kernel then uses the in-process SQLite store that step A6 makes the default, and refuses to start if it cannot. No database container is added.
  - The site env example sets the switch from step C-A7a that turns command-line providers off, because a subscription bridge is offered only on the signed-in person's own machine (DESIGN.md section 10, decision 12).
  - Personal values leave the unit and go to the site env file.
  - The unit keeps binding every interface until F15a.
- **Reuse.** The release job's tarball and checksum file (fact 24); the unit at `eng/spark/intochat-spark.service:1-30`; the home key at `sdk/IntoChat/Software/IntoChatOSNames.cs:15`; the storage selection that A6 changes at `os/IntoChat.Kernel/Hosting/RuntimeHostStorageConfiguration.cs:25-40`; the interim procedure from F2a, which this replaces.
- **Files.** `eng/spark/intochat-spark.service`; new `eng/spark/update.sh`; `eng/spark/cluster.env.example`; `eng/spark/README.md`; `docs/reports/pgx-cluster-400-e2e-benchmark-report.md` (the unit name); one fact for this unit's launch path, beside step E2's launch-path tests.
- **Done when.** With a person on the head node, after A6 and A7 are merged and the first pre-release (A16a) is published: the update script installs that pre-release and prints the state check; after a reboot the unit starts from `/opt` and `/cluster/status` reports the installed version; a setting changed before the reboot is still there; the kernel reports a durable state store; all kernel data is under one home folder and no new file appears outside it; the script switches back to the folder that ran before and forward again. Only one published version exists at this point, so the switch back is made to the last interim build from F2a if that build was made after A6 merged, and otherwise between two installs of the same pre-release. The move from the first pre-release to the second is A16's proof and uses this script. A fact added by this step starts the bare kernel the way the unit does (the home in the unit's form, no supervisor) twice on one home and reads the same custody root and the same device id both times. On the head node the device id that the state check prints is the same before and after the reboot and after the switch of version. The site env file on the box holds the VPN range in its client-network list, and the unit's environment no longer holds the interim line. Once a build that holds E4b is installed on the box (the first pre-release is cut before E4b): the presence file is under the home and no other user can read it; a request on the box that carries the token read from that file is accepted by E4b's check, and the same request without the token is refused. The unit file in the repository holds no user name, home path or address, and the F16 guard covers it.
- **Size.** M.
- **Depends on.** F11 (the client-network option), F16, F17; steps A6 and A7; step E2 (M1) for the identity and its launch-path test; step E4b (M2) for the name of the presence setting and for the proof of it on the box; the first pre-release from step A16a, which carries the linux-arm64 kernel tarball. This step does not wait for A16.

### F18a. Service user

Split out by the review.

- **What.** Move the gateway from a personal account to a service user: access to the container engine, the ssh key to the worker, read access to the models and the image tool, write access to the home folder, and, if F3a is built, permission to start and stop the one voice unit. This is a written procedure in the runbook, done by hand. The service user is the kernel's operating-system user, so it is also the user that later runs the commands of step E7a (DESIGN.md 6.6). The runbook names this user as the one who runs E7a's commands, the commands of step H1a, the publish command of step G11 if that step is built, and every person-only command on the box.
- **Reuse.** The runbook from F17; the unit from F18.
- **Files.** `eng/spark/README.md`; `eng/spark/intochat-spark.service` (the user line reads from the site env file or names the service user).
- **Done when.** With a person on the boxes: the unit runs as the service user; the status shows both nodes' memory (the ssh read succeeds); an on-demand Muse start and one image job complete; no file the gateway needs lies in a personal home folder; where the kernel writes a presence file (F18), the file is owned by the service user and no other user can read it. The runbook names the service user as the one who runs those commands.
- **Size.** M.
- **Depends on.** F17, F18.

### F15. Paired callers through the tunnel

Rewritten to obey DESIGN.md 6.2, 6.3, 6.4 and 6.9. The original step read a client certificate and a signed grant on the port 7443 listener; that listener is deleted. This step and step E9 land together. E9 supplies discovery by peer id and, in the saved cluster record, the device id of the paired cluster, which is the key of E4's seam. Its proof is chat inference through the tunnel on the first route this step declares. E9 does not edit `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs`.

Order of landing: (1) this step's first pull request, with the tunnel source of the resolver and the scope declarations, chat completions first; (2) E9, which adds the device id field to `sdk/IntoChat.Sdk.AI/Registry/SparkClusterStore.cs`; (3) the rest of this step, with the desktop clients on the seam and the broadcast rule, stacked on E9's change to that file.

- **What.**
  - **The kind of peer.** Pairing a person's machine with the cluster always creates a shared box (DESIGN.md 6.2). The machine holds scopes on the box. The box holds none on the machine, gets no envelope scope and is not trusted as a publisher. Nobody marks the cluster as an own device. This step adds no path by which the gateway calls into a paired machine.
  - **One peer.** The cluster is one device to pair with: the kernel on the head node.
  - **Caller.** A second source for the F11 resolver. When a request arrives on a tunnel connection, the caller is the paired peer that E's tunnel attached to the connection: device id and display name from the cluster kernel's own peer record. Label headers are ignored for such a request. No grant header and no certificate is read.
  - **Scope declarations, all of them.** Each gateway route declares the scope it needs: chat completions, the model list, status and health need `compute.infer`; images need `compute.image`; the voice socket needs `compute.voice`. The chat completions route is declared first, and E9's proof uses it. The metrics routes and anything administrative declare no scope, so they stay closed to peers. In host mode the package registers the three compute scopes as enforced, through the seam of step E8. The per-peer limits that E keeps in the peer record are enforced by E's layer before the queue: step E4 counts requests per device per minute on every tunnel request, with the limit taken from the scope.
  - **Desktop.** When the saved cluster record holds the device id of a paired cluster, the chat client, the image call, the model list and the status read send through the HTTP handler that E4's seam returns for that device id, and both voice clients use the WebSocket connection the seam returns in place of a `ClientWebSocket` of their own. No address is read or saved for a paired cluster, and no local port is opened.
  - **Busy voice through the tunnel.** F12a reads a refused upgrade from `ClientWebSocket`. For a paired cluster the same 409 status and holder header are read from the seam's connection attempt.
  - **Discovery.** While the saved record holds that device id, the desktop sends no UDP broadcast and offers no candidate for that cluster. The responder and the broadcast themselves are deleted in F15a.
  - **Pairing on the box.** The cluster is paired with the command from step E7a, run on the head node by the kernel's operating-system user (the service user of F18a), which holds the presence token (step E4b) through the presence file that F18's unit makes the kernel write. The runbook gains the commands for pairing, scopes and revoking. Peers and scopes survive a restart through E's file store (E2a) under the home that F18 set.
  - The LAN path with the label stays for desktops that are not yet paired. The card's access line shows, per caller, "paired device" or "LAN, name not verified".
- **Reuse.** The resolver from F11 (`software/nvidia/spark/Internal/SparkCaller.cs`); the route group at `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs:19-56`; the desktop seams named in F11a and at `software/intochat/assistant/Internal/ModelFabric.cs:187-203`; the saved record in `sdk/IntoChat.Sdk.AI/Registry/SparkClusterStore.cs:9-12` and its broadcast at `:160-211`. From workstream E (names as in its design, they may change): the feature the tunnel attaches to a connection (E4); the scope metadata on routes and the scope registration (E8); the client seam that returns an HTTP handler and a WebSocket connection for a device id (E4).
- **Files.** `software/nvidia/spark/Internal/SparkCaller.cs`; `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs`; `software/nvidia/spark/NvidiaSparkSoftware.cs`; on the desktop `software/intochat/assistant/Internal/Providers/IntoChatClusterDiscovery.cs`, `software/intochat/assistant/Internal/ModelFabric.cs`, the two voice clients (`software/intochat/calls/Internal/CallsVoiceAndEndpoints.cs`, `software/intochat/perception/Internal/PersonaPlexVoiceBackend.cs`) and `sdk/IntoChat.Sdk.AI/Registry/SparkClusterStore.cs` (the broadcast rule; E9 adds the device id field in the same file first, and this step's change is stacked on it); `eng/spark/README.md`; specs.
- **Done when.** A test with two kernel processes and separate homes, on E's test setup (E3a): a paired peer that holds `compute.infer` gets 200 on chat and on the model list through the tunnel, and its metrics rows carry the device id from the peer record whatever label it sends; a paired peer without `compute.voice` gets 403 on the voice socket, and without `compute.image` gets 403 on images; a tunnel request to a gateway route that declares no scope is refused; a process that is not paired reaches no gateway route through the tunnel; a second voice device gets the busy answer with the holder through the tunnel; with the device id of a paired cluster in the saved record the desktop sends no broadcast. A search finds no scope declaration for a gateway route outside `software/nvidia/spark`. With two machines: a Mac paired with the cluster, with the LAN address removed from its saved record, completes a chat, an image and a voice call; the pairing is of the kind shared box, and the cluster's kernel holds no scope on the Mac; the card shows "paired device" and the name from the peer record; after the peer is revoked on the box the next request fails and an open voice call closes.
- **Size.** L (raised from M by the review: it changes how the chat client, the image call and two voice sockets reach the cluster, plus the saved record).
- **Depends on.** Workstream E: E2, E2a, E3 to E5 (with E3a for the test setup), E4b, E7, E7a, E8, and E9, which lands together with this step. Step A10: the native mesh library inside the linux-arm64 kernel tarball, in a release that F18's script has installed on the head node. F11, F12, F12a, F18, F18a. The desktop edits in the assistant package are made by F on top of C's latest wave and reviewed by C's lane.

### F15a. Close the LAN path

New. DESIGN.md 6.9 and 6.11: the gateway stops listening on every interface after the two-machine test outside the LAN (E11). Until then the interim LAN rules stay, and the VPN entry with them.

- **What.** When E11 has passed and the owner confirms that every team device is paired:
  - the unit binds the loopback address only;
  - the interim code is deleted: the LAN label source of the resolver, the client network list with the VPN entry, the label headers and the desktop handler that sends them; the VPN entry also leaves the site env file on the box and the example;
  - the UDP responder, the desktop's broadcast and the candidate record of F10 are deleted; E's discovery by peer id replaced them at E9;
  - the bench then runs from a paired Mac through the tunnel or on the box, and each result folder states which.
  - The runbook keeps the repair path that does not depend on IntoChat.
- **Reuse.** The unit from F18; the resolver from F11 and F15.
- **Files.** `eng/spark/intochat-spark.service`; `eng/spark/cluster.env.example`; `software/nvidia/spark/Internal/SparkCaller.cs`; `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs`; `software/nvidia/spark/Internal/NvidiaSparkDiscoveryResponder.cs`; `software/nvidia/spark/NvidiaSparkOptions.cs`; `software/nvidia/spark/NvidiaSparkSoftware.cs`; `sdk/IntoChat.Sdk.AI/Registry/SparkClusterStore.cs`; the desktop handler from F11a; `eng/spark/README.md`.
- **Done when.** With a person and two machines: from an unpaired machine on the LAN a connection to the gateway's port is refused; a paired Mac still completes a chat, an image and a voice call. A search finds no `IsPrivateOrLoopback`, no client network option, no label header name, no VPN range and no discovery responder in `eng/spark` or `software/nvidia/spark`, and no broadcast call in `sdk/IntoChat.Sdk.AI/Registry/SparkClusterStore.cs`. The runbook states the repair path.
- **Size.** S.
- **Depends on.** F15; E9; E11; the owner's go-ahead.

### F19. Verification pass and final report

Changed by the review: the drill that removed and reinstalled the worker's services is cut. It put the one cluster the team uses at risk for a second cluster nobody has.

- **What.** Without taking anything down: run the runbook's verify section and the manifest check on both boxes; run the update script in a clean linux-arm64 container (download, checksum, unpack, and a syntax check of the unit file); render the compose files from the example env file; write down every manual step the runbook did not cover and fix the runbook until there is none; regenerate the report from the result folders. The report says plainly that a rebuild from nothing was not performed.
- **Reuse.** F1, F16, F17, F18, F18a.
- **Files.** `eng/spark/README.md`; `docs/reports/spark-results/<date>-verify/`; `docs/reports/pgx-cluster-400-e2e-benchmark-report.md`.
- **Done when.** The verify output for both boxes and the container log are in the results. The list of manual steps that were not written down is in the pull request together with the runbook changes that close each one. The final report regenerates from the result folders and states that a full rebuild was not performed. Needs a person with shell access.
- **Size.** S (was M).
- **Depends on.** F17, F18, F18a.

## Review findings and how each was resolved

The reviewer's verdict was "sound with fixes". Every problem, missing step, proposed cut and size correction is listed.

### Problems

| # | Severity | Finding | What the design now does |
| :-- | :--- | :--- | :--- |
| 1 | Blocker | F11 (breaks F12, F13, F14): the interim caller has no unique source on the desktop. Every install is `owner`, so all teammates would be one caller. | Changed F11 and added F11a. The label is the device id and display name from workstream E's identity step, because DESIGN.md 6.2 puts that step in E; F does not create a second id. The key for fairness and usage is the device id. Callers without a label are keyed by address, so machines are separated even if the identity step slips. Step E2 is in M1 (DESIGN.md 6.2 and section 8), so the label has its source before F11a in M2. |
| 2 | Major | F12: a 120 s queue wait meets the desktop's 120 s limit, its two retries and its circuit breaker. The busy sentence never reaches the person and a busy cluster can stop all chat. | Changed F12: chat waits 45 s, never more than 60 s, and answers in the OpenAI error shape. Added F12a: `cluster_busy` and `insufficient_memory` are not retried and not counted by the breaker, with a fact for "shown once". |
| 3 | Major | F12: the desktop cannot read a 409 body on a refused WebSocket upgrade. | Changed F12 (holder id in a response header, details in `/cluster/status`) and F12a (both voice clients collect response details and read the status). |
| 4 | Minor | F11: a display name in a header breaks for non-Latin names. | Changed F11: the device id is ASCII; the display name is percent-encoded, with a fact for a non-Latin name. |
| 5 | Major | F6, F11, F12: nothing said what happens to desktops that have not updated. | Changed F11 (callers without a label are accepted as unknown devices) and F6 (unknown ids and image-with-wrong-model are routed and flagged for a week before they are refused). The risk that an old desktop still retries a busy answer is listed under Risks. |
| 6 | Major | F4: the fused-draft trial cannot meet the adopt rule without giving up vision, images or loaded voice, and the owner question did not say so. | Added F4a as its own step, run only with approval. The owner question now states the cost. DESIGN.md section 10, decision 8, already carries the same note. |
| 7 | Major | F4: a Compose override replaces the whole command, restarts depend on a fixed sleep, and the JSON needs shell quoting. | Added F2b: the command is built from variables, a trial is one env file, and there is one restart script. |
| 8 | Major | F3, F4: the reserve used a memory figure the GPU runtime does not see the same way; a full page cache makes starts differ between trials; a flat 8 GiB is above what the worker has free. | Changed F3 and the protocol: the restart script drops the page cache before every engine start and records the KV capacity line; the reserve applies only to on-demand starts, only on the node where they start, and its level comes from F3's measurement. |
| 9 | Major | F1, F16: a rendered compose file in `config.json` would commit a token and addresses, and result folders under `eng/spark` would trip the guard. | Changed F1 (fixed key list, a fact that a token is never written), moved results to `docs/reports/spark-results/`, changed F16 (the guard is scoped by folder and skips test sources). One difference from the reviewer's wording: the guard holds no list of the site's own values, because that would put them in the test; it forbids home paths and private addresses in the guarded folders. |
| 10 | Major | F1: cache hits hide prefill time; temperature was not tied to what the desktop sends; the tool cannot see the image digest or engine version from a Mac. | Changed F1 and the protocol: a random marker per run with one cached run kept, two passes (temperature 0 and the desktop's settings), digest and version served by the gateway, and the baseline run again at the end of each trial day. |
| 11 | Minor | F2: "the benchmarked build may be gone" was overstated; the Muse image is also a floating tag; checking methods needs no restart. | Changed F2: compare digests on both boxes with the public tag's digest, pin both images, check methods in a throwaway container on the head node. |
| 12 | Major | F6: (a) image with a DeepSeek id is silently moved to Muse; (b) the "1M" search would hit SDK model cards; (c) only labels changed, while the desktop's route still assumes far more context than the engine has. | Changed F6: (a) `intochat/auto` keeps the switch and names the chosen model; an explicit id without vision gets 400; (b) the search is limited to the cluster mode labels; (c) the reported context goes into the route's value, with a fact that the cluster route is still chosen at 12,288. Trimming a long chat to that value is step C-A9 (M2) in workstream C; F6 supplies the context size per model. |
| 13 | Minor | F9: extracting a router is a larger job than a move of code. | Changed F9 to the reviewer's cheaper route: delete the chat registration if unused, else a standard client on the gateway's loopback address. No router class is extracted. |
| 14 | Major | F10: (a) voice, perception and image read the stored file directly; (b) old files have no flag; (c) the typed address wins over the file; (d) the cluster id can be replayed; plus one broadcast leaves on a single interface. | Changed F10: the rule lives in the store's resolve methods; a record without the flag counts as confirmed; a typed address counts as confirmed; an address change needs one more click. Not accepted: a broadcast per network interface. E's discovery by peer id replaces this path at E9 (DESIGN.md 6.9); the typed address remains the fallback, and the limit is listed under Risks. |
| 15 | Minor | F14: the card shows live values but the screen refreshes only by hand; saving on every poll writes grain state; the devices-screen row duplicates the card. | Changed F14: a timer while observed, through `ShowEphemeral`. The devices-screen row is cut from this workstream; that screen is E's, and E7 shows the cluster there as a peer row (DESIGN.md 6.9). |
| 16 | Major | F16: the gateway's own compose call passes no env file, and the slot count for F12 comes from a value the unit does not load. | Changed F16 (an option for the env file, passed in the gateway's compose calls, loaded by the unit) and F12 (capacity is an option, default 4, filled from the site file). F2b gives every new variable a default, so nothing breaks before F16. |
| 17 | Minor | F3: "voice on demand" had no step behind it. | Added F3a, size M, built only if F3 measures a cold start of 20 s or less (DESIGN.md section 10, decision 12). |
| 18 | Major | F6 to F13: the "done when" facts need fakes and a route test host that the package does not have. | Added F1a, built before F6. |
| 19 | Minor | F18: size M hid four jobs; Postgres is needed by nothing until pairing; the tarball is built without Native AOT. | Split: F18 (unit, env file, home, update script) and F18a (service user). The Postgres part is dropped altogether, because DESIGN.md 6.1 puts SQLite in the kernel and 6.5 keeps peers in a file store. The runbook states the tarball is self-contained. |

### Missing steps

| # | Missing step | What the design now does |
| :-- | :--- | :--- |
| 1 | A way to get each gateway change onto the head node before F18 exists. | Added F2a. |
| 2 | An interim identity on the desktop. | Owned by step E2, which is in M1 (DESIGN.md 6.2). Added F11a to send it. |
| 3 | A test harness and seams for the Spark package. | Added F1a. |
| 4 | An ordered engine restart script. | Added in F2b; described in the protocol. |
| 5 | Desktop changes so a busy answer is shown once. | Added F12a. |
| 6 | A compatibility rule for desktops that have not updated. | In F11 and F6. |
| 7 | A bench identity and bypass rule. | In F1 and F12: the bench is the caller `bench`; a cell with another caller active during it or in the ten minutes before is marked and left out. No bypass is built, because a way around the queue would be a hole in it. |
| 8 | A definition of the quality check. | In the protocol: 25 pass-or-fail tasks, a floor from three baseline runs. |
| 9 | An owner question on what the fused-draft checkpoint costs, and a conditional step for voice on demand. | The question about the checkpoint is under "Decisions for the owner", with step F4a. Voice on demand is step F3a, decided by the 20 s rule of DESIGN.md section 10, decision 12. |
| 10 | A check of the packaged macOS app for the Local Network permission, and of Windows machines with several adapters. | The macOS check is in F7's last "done when" line; the usage text is added by step B8. The Windows case stays unfixed on the old path: see problem 14 and Risks. |
| 11 | Pin the llama.cpp image as well. | In F2. |

### Proposed cuts

| # | Cut proposed by the review | Decision |
| :-- | :--- | :--- |
| 1 | F19 rebuild drill. | Accepted. F19 is now a verification pass with nothing taken down. |
| 2 | F17 install script with a dry-run mode. | Accepted. F17 keeps the manifest, the voice unit, the build recipe, the env example and the runbook. The final report says a rebuild is documented and has not been proven. |
| 3 | F13's 90-day file log and `/cluster/usage` route. | Accepted for the file log of single requests and for the `/cluster/usage` route. Changed by DESIGN.md 6.10 for the totals: they are daily, are kept in the cluster kernel's state store and survive a restart (F13, now size M). Caps stay out (DESIGN.md section 10, decision 12). |
| 4 | F4's T6, and T7 and T9 as optional. | Accepted. T6 is F4a; T7 and T9 are marked optional. |
| 5 | F18's Postgres on the Spark. | Accepted and taken further: dropped, per DESIGN.md 6.1. |
| 6 | F14's cluster row in the devices screen. | Accepted. F does not edit that screen at all; deleting its fake values is E7's, and E7 shows the cluster there as a peer row. |
| 7 | F10's picker for several candidates. | Accepted. One confirmation; with two answers the person types the address. |

### Size corrections

| Step | Design | Review | Now |
| :--- | :-- | :-- | :--- |
| F1 | M | L | L |
| F2 | S | S, schedule first | S, first in build order |
| F3 | M | M, plus M if voice goes on demand | M; F3a is M |
| F4 | L | L for T1 to T5, another L for T6 | L; F4a is L |
| F8 | S | M | M |
| F9 | S | M as written, S with the cheaper route | S, with the cheaper route |
| F10 | M | L | M after the cuts named in problem 14 and cut 7 |
| F12 | L | L, plus S to M on the desktop | L; F12a is M |
| F13 | M | S after the cut | M: daily totals in the state store (DESIGN.md 6.10) |
| F15 | M | L | L |
| F18 | M | L unless split | M; F18a is M |

### Cross-workstream check

The first rows come from the check of the first draft. The rows from "The caller label" down come from the consistency check and the builder check of all nine files.

| Item from the check | Resolution here |
| :--- | :--- |
| Storage: A recommends SQLite, F asked for Postgres on the Spark. | F obeys DESIGN.md 6.1. No Postgres. |
| Port 7443: E deletes it, F named it as the first thing it needs. | F no longer needs it (DESIGN.md 6.3). F15 uses the tunnel. |
| Identity: each workstream invented one. | F uses E's device identity (step E2, DESIGN.md 6.2). |
| Usage: C and D delete the app, F13 built usage per person. | F13 keeps a daily total per device in the cluster kernel's state store, and F14 shows it in Settings (DESIGN.md 6.10). |
| Cluster unit and home: A9 against F18. | F18 owns the unit; A9 is a pointer to it; A owns the home resolver. |
| Discovery: F7 and F10 against E6 and E9. | F hardens the existing UDP path (F7, F10). E9 replaces it; F15 stops using it for a paired cluster; F15a deletes it. |
| Mesh Devices screen. | F does not touch it. E7 binds it and shows the cluster as a peer row. F's card stays in Settings (F14). |
| A16's upgrade proof cannot work while the unit pins a channel. | F18 deletes the channel line; the update script installs any version it is given, pre-releases included. |
| Default embedding model: C asks F. | Outside F. Step C-A5 owns it (DESIGN.md 6.9). |
| Kernel HTTP security. | Outside F (steps E4a and E4b), apart from F15a closing the LAN bind. |
| The caller label needed E2 while section 8 had E2 in M3. | Section 8 now has E2 in M1. F11a names it in its "Depends on". |
| Use was held in memory and lost at every gateway restart. | F13 keeps daily totals in the state store. It is size M. |
| Start mode: A assumed the supervisor with `--headless`; F18 starts the bare kernel. | The bare kernel (DESIGN.md 6.13). A9a is dropped. F18 says how the two majors from A's review are settled. |
| F18 and A16 waited for each other. | F18 installs from the first pre-release (A16a, end of M1). A16 uses F18's script in M4. Neither waits for the other. |
| Native mesh library for the cluster's kernel: no step built it. | Step A10 builds it into the linux-arm64 kernel tarball and step A11 boot-checks that tarball. F15 names A10 in its "Depends on". |
| Scope declarations in the gateway's route file: E9 against F15. | F15 owns all of them. E9 does not edit the file; the two steps land together. |
| Tunnel client seam: F15 expected a loopback base address. | F15 uses the HTTP handler and the WebSocket connection from E4's seam, keyed by device id. No address and no port. |
| macOS Local Network usage text: handed to B, and B had no step. | Step B8 adds it. F7 checks and reports. |
| Loopback-only bind: when the gateway stops listening on every interface. | After E11 (DESIGN.md 6.9 and 6.11). F15a, in M4. |
| Documents: F5 edited an older plan itself. | F5 rewrites its own report and its own package texts. The older plan's correction goes to A15. |
| What a shared cluster is to a teammate's machine. | A shared box (DESIGN.md 6.2). F15 states it and adds no call from the cluster into a paired machine. |
| What "in person" means on a box with no screen. | The command of E7a, run by the kernel's operating-system user with the presence token (DESIGN.md 6.6). F18's unit sets the presence setting that E4b names, and F18a's service user is that user. |

## Decisions for the owner

The last column gives the decision in DESIGN.md section 10 (numbered 1 to 12) that each question falls under. Approving the design accepts the recommendations. The question numbers of the first draft are kept; the numbers that are missing are questions no longer asked, listed under the table.

| # | Question | Options | Recommendation | DESIGN.md |
| :-- | :--- | :--- | :--- | :-- |
| 1 | Before pairing exists, who may use the cluster on the LAN? | (a) LAN trust with names: only the box's own subnet, names are labels, a found cluster needs one confirmation, prompts stay unencrypted on the LAN as today. (b) Close the cluster to everyone except the owner's machine until pairing lands. | (a), provided only the team's machines are on that network. With (a) anyone on that network can use the GPUs and claim any name. It closes the worst holes and stops short of access control. | 8 |
| 3 | When the cluster is full, what happens to a request? | (a) Wait in the fair queue, then a clear busy message. (b) Also fall back to a model on the person's own machine. (c) Also fall back to a cloud provider. | (a). (b) only for people whose routing profile is already local first. Never (c) on its own: it would send prompts meant to stay private to an outside company. | 8 |
| 4 | What does a second voice caller get? | (a) A busy message naming the device that holds the call. (b) Today's behaviour: the new call cancels the running one. (c) A busy message plus a time limit when someone waits. (d) A second voice engine, which costs memory chat needs. | (a). Look at (c) only if it becomes a real annoyance. | 8 |
| 7 | May the cluster switch to the fused-draft checkpoint if it wins its trial, and may the trial run at all? | (a) Run F4a and switch if it is at least 30% faster single stream, quality holds and memory holds. (b) Do not run it; stay on the current checkpoint and its built-in head. | The trial is the owner's call, with the cost stated: at the memory share the public runs used, it probably costs vision (Muse), images and always-loaded voice, plus about 170 GB of new weights per node and possibly a patched image. If it runs, switch only under (a). | 8 |
| 8 | What speed is good enough to stop tuning? | (a) Stop at the first configuration that meets the adopt rule. (b) Keep going to a target figure. (c) A fixed budget of trial days. | (a), with (c) as a ceiling of one week of trial days. The single-stream figure in the existing report is 27.6 tokens per second, taken with flags that have changed since, and no public two-Spark measurement gives a target. | 8 |
| 10 | May the cluster's kernel keep state on disk? | (a) Yes, in the kernel's own SQLite store under its home. (b) No. | (a). DESIGN.md 6.1 decides this for every device. The original design asked for a Postgres container; that is withdrawn. | 1 |
| 11 | Which models does a second cluster download by default? | (a) All four, including the uncensored model. (b) DeepSeek, FLUX and voice by default; the uncensored model as an opt-in entry. | (b). Nothing is removed from the existing cluster. | 8 |
| 12 | Shell access to the boxes, and quiet windows for restarts. | Who runs F2, F2a, F2b, F3, F3a, F4, F4a, F5, F13, F17, F18, F18a, F15, F15a and F19 on the boxes, and when the cluster may be restarted. | Name one person. Trials run when the status shows nobody active. | 10 |

No longer asked:

- **2, the third-party VPN.** Settled by DESIGN.md 6.11: its range stays as a visible entry in the site settings file until E11 has passed. F18 writes the entry switched on for the existing cluster, and F15a removes it.
- **5, voice loaded or on demand.** DESIGN.md section 10, decision 12, goes ahead unless the owner objects: on demand if a cold start takes 20 s or less, otherwise loaded. F3 measures; F3a builds the on-demand case.
- **6, who sees usage, and caps.** Decision 12 as well: everyone on the team can see which devices are using the cluster, and there are no caps. Prompt text is never kept on the cluster.
- **9, how the cluster is updated.** Settled by DESIGN.md 6.13: a person runs F18's pinned script, and there is no self-update.

## Calls the designer made

The owner should know about these. None needs an answer unless it is wrong.

From the original design:

- No change to `framework/src` is needed anywhere in this workstream.
- The caller label before pairing is a label and proves nothing. No signed team key is built: secrets in this codebase are added only at the egress layer and never over plain HTTP, so a signing scheme would add a secret path that pairing replaces in the same iteration.
- Fairness is one plain class in the gateway process, with no grain and no v2 compute-pool primitive behind it.
- No quotas and no use of `ICompute`.
- Administrative routes are loopback only.
- The bench tool is a file-based C# app. Its results are committed to git.
- Bench prompts are real prose and code, never random tokens.
- The gateway asks the engines for their real context length.
- An unknown model id becomes a 404 after a week. This may surface desktop settings that were wrong but were silently accepted.
- A found cluster needs one confirmation before anything is sent to it. Today's zero-click first connection is removed on purpose.
- Status wire changes are additive. Existing true-or-false fields keep the meaning "can serve".
- Updates are a pinned tarball and a script. The AppImage comment in the unit is deleted and nothing is built in its place.
- The head node keeps using ssh to the worker for memory and on-demand starts. No second agent process on the worker.
- Queue position is shown in Settings and stays out of the chat transcript.

Made while merging the review and DESIGN.md section 6:

- The key for fairness and usage is the device. Two devices with the same display name are two rows.
- A caller without a label is keyed by its address.
- The display name is percent-encoded in a header; no registration route is added.
- The bench gets no way around the queue. Contended cells are dropped.
- For an image sent with `intochat/auto` the gateway still picks Muse and says so; for an explicit id without vision it refuses.
- Usage is a small daily total per device in the cluster kernel's state store (DESIGN.md 6.10). One small grain holds it; nothing else of this workstream is kept in the store.
- Rows served to LAN callers leave out tool names once rows carry a device label.
- The guard test forbids kinds of values by folder and holds no list of the site's own values.
- The cluster's head node starts the bare kernel and leaves the supervisor out. DESIGN.md 6.13 now says the same.
- F15 is split: pairing support in M3, closing the LAN path in M4 (F15a), because DESIGN.md 6.11 keeps the VPN entry until E11.
- No automatic re-bind to "the same cluster id" after an address change. E's discovery by peer id (step E9) is the real answer.
- The three scopes map to routes as: chat, models, status and health to `compute.infer`; images to `compute.image`; the voice socket to `compute.voice`.
- The desktop default image size becomes 512 by 512 until the larger size is measured.

Made while bringing the file in line with the rewritten DESIGN.md:

- Daily usage totals are stored under the same caller key the queue uses, so a caller without a label is stored under its address, on the box only.
- Usage writes are batched, and the number of days kept is an option; no request waits for the store.
- The metrics routes and the administrative routes declare no scope, so a paired peer cannot reach them through the tunnel.
- With one published version in M2, F18's switch back is checked against an interim build or a second install of the same pre-release.
- F14 adds the cluster card's fixture itself, with B1's helper, as E7 does for its own screen.
- In the owner's table the question numbers of the first draft are kept, with gaps.

Made in the second pass:

- Between the first deploy of F11 and F18, the VPN entry is one line in the unit's environment on the box. The ruling names only F18's move; this line covers the time before it.
- The example site file shows the VPN entry as a visible line. On the existing cluster it is switched on.
- F16 writes H1a's two settings under the names H's file gives and does not wait for H1a. H1a corrects a name that changes.
- The presence proof on the box is made on the first build that holds E4b. F18's other "done when" lines do not wait for it.
- "Discovery by peer id" is kept as DESIGN.md 6.9's name for step E9. The id itself is the device id.
- F15 lands in three parts around E9: scope declarations, then E9, then the desktop clients.
- A state of the cluster card that the existing controls cannot show is written in words. No new control variant is asked of B.
- F10's section moved up with its milestone. Its content is unchanged apart from the review line.

## Risks

- Each trial restarts an engine that reloads about 160 GB. The team loses chat for minutes each time.
- The built-in MTP head may again accept almost nothing. Causes that cannot be ruled out from the repository: weights missing in this checkpoint, the build not loading them, or unsuitable prompts in the earlier attempt. With one MTP layer, acceptance is expected to fall for the second and third token.
- The trials may end with no adopted change. That is a valid result; no speed figure is promised.
- The fused-draft checkpoint on two Sparks needed patched images in public reports, crashed for some people with speculative decoding on, and was run at a memory share that does not fit beside loaded voice today.
- The unverified claim that NVFP4 is "storage only" on this chip family. If true, the choice of checkpoint matters more than speculative decoding.
- The real cluster env file has not been seen. It may hold flags or an image override that change the picture. F2 settles this.
- Until F15, names can be faked by anyone on the LAN and prompts travel unencrypted, exactly as today.
- If E2 slips out of M1, desktops are told apart only by address until it lands. Two machines behind one address would share a caller. If E2 slips behind the first build that keeps data (A6), preview data may be reset (DESIGN.md 6.2); on the box that means its settings and the daily usage totals.
- The whole kernel listens on the LAN port until F15a, including routes outside the gateway such as the update endpoints. This workstream does not fix that; DESIGN.md 6.9 gives it to E (steps E4a and E4b) and to the security pull requests in A3.
- A desktop that has not updated still retries a busy answer twice and can trip its own circuit breaker. The 45 s wait shortens that; it does not remove it.
- A role bound to the cluster has no per-request fallback (fact 11), so a busy or failing cluster fails the turn. A person will see "busy" where today they sometimes see a slow answer.
- The fair queue only holds if nothing else talks to the engines directly. The engines listen on loopback and F9 removes the second path; a later direct client would go around the queue.
- The old UDP discovery sends one broadcast on one interface. On a Windows machine with several adapters, or a Mac with a VPN up, it can miss the cluster. The typed address is the fallback until E's discovery by peer id replaces it at E9.
- The packaged macOS app may be unable to broadcast without a Local Network usage text (fact 25). F7 checks in M1; the text is added by step B8 in M2. In between, a packaged build may need the typed address.
- A rebuild from nothing is documented and checked piece by piece. It has not been proven. The first real second cluster will find gaps.
- The release pipeline on this branch does not parse (DESIGN.md section 2), so there is no published linux-arm64 tarball yet. F18 waits for the first pre-release (step A16a); F2a covers the time until then.
- Making the cluster's kernel durable raises the cost of its open LAN posture. F18 lands in M2 and F15a in M4; in between, the box keeps state while still bound to every interface.
- Voice may be slow or unreliable to start on demand. Above a 20 s cold start it stays loaded under the rule in F3, and the memory left for context and drafts is smaller.
- Until A6 and F18 are on the box, usage totals are lost when the gateway restarts, and each deploy is a restart. After that they are kept as daily totals (F13).
- Several steps need a person on the boxes. If shell access is slow to arrange, M2 slips.
- Anyone with a shell on the head node as the service user holds the box's presence token. That person can pair devices, change scopes and see requests as they pass. The shared-box rule (DESIGN.md 6.2) keeps this from reaching into a paired person's brain. It does not protect what a person sends to the cluster.
- After F15a a typed cluster address reaches nothing from another machine. The typed-address row is in C's Settings package, and this file does not remove it.
- Between the first deploy of F11 and F18, the VPN entry is one line in the unit's environment, set by hand. If that line is left out, machines that reach the box through the VPN are refused until it is added. The interim deploy section says so.
- After F15a the bench runs through the tunnel from a paired Mac or on the box. Through the tunnel it is counted by E4's request limit per device for `compute.infer`. A run that meets the limit is marked in its result folder; a run on the box does not pass the tunnel.
- Seven steps of this workstream edit files of the assistant and settings packages (F6, F8, F10, F11a, F12a, F14, F15). Each is rebased on C's latest wave and waits for a review by C's lane. A slow review there slows these steps.

Where DESIGN.md section 6 meets code that does not fit it yet:

- 6.10 keeps daily usage totals in the cluster kernel's state store. Today the package keeps nothing beyond a ring in memory (`software/nvidia/spark/Internal/NvidiaSparkMetrics.cs:7-8`) and has no grain, and the unit on the box runs with storage lines that fall back to memory (`eng/spark/intochat-spark.service:25-26`; `os/IntoChat.Kernel/Hosting/RuntimeHostStorageConfiguration.cs:33-37`). F13's totals are durable on the box only once A6 and F18 are there.
- 6.3 gives callers an HTTP handler and a WebSocket connection, never an address. Today the desktop's cluster clients are built around an address: the inference client sets a base address (`software/intochat/assistant/AssistantSoftware.cs:114-119`), discovery saves one (`software/intochat/assistant/Internal/Providers/IntoChatClusterDiscovery.cs:34-43`), and the calls client owns a `ClientWebSocket` (`software/intochat/calls/Internal/CallsVoiceAndEndpoints.cs:649`). F15 therefore changes how these clients are built, which is part of why it is size L. F12a reads a refused voice upgrade through a `ClientWebSocket` option; for a paired cluster that reading depends on E4's seam exposing the same status and header.
- 6.13 has the cluster's kernel carry the native mesh library. Today the kernel tarball job is a plain publish with no native build step (`.github/workflows/_release-packages.yaml:37-49`). Until step A10 changes that job, F15 cannot be proven on the box.
- 6.6 ties "in person" on the box to the presence token, a file under the home (`sdk/IntoChat.Sdk.Cloud/Boot/PresenceFile.cs:36`). The unit today sets only `INTOCHAT_HOME` (`eng/spark/intochat-spark.service:19`), which is not the key that file's lookup reads (`sdk/IntoChat.Sdk.Cloud/Boot/PresenceFile.cs:9`). The pairing command of E7a finds the token in the intended home only after F18 sets the home in the form A7 defines.
- The ruling has F18's unit set one setting, named by E4b, that makes the kernel write its presence file. At the commit read the file is written by the presence validator when a home or an explicit file is configured (`os/IntoChat.OS/Custody/Identity/Accounts/PresenceProofValidator.cs:140-146`), but that validator is registered only when the posture is `Open` (`os/IntoChat.OS/Custody/Identity/Accounts/IdentityAuthenticationHosting.cs:38-41`; `os/IntoChat.OS/Custody/Identity/Accounts/IdentityHosting.cs:77-80`). The boot manifest fills the posture (`os/IntoChat.OS/Boot/KernelBootstrapHosting.cs:51`); the unit starts the bare kernel and sets no posture (`eng/spark/intochat-spark.service:13`, `:16-27`). So today no line of the unit gives the box a presence file that the check reads. E4b closes that gap and names the setting; F18 sets it. Until a build with E4b is on the box, person-only commands there are refused.
- 6.11 makes the VPN range a visible entry in the site configuration. Today it is a literal in the gateway's check (`software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs:70`), and the unit loads no env file: its values are `Environment=` lines (`eng/spark/intochat-spark.service:16-27`). So the entry is one such line between F11 and F18, and a site-file entry from F18 on.
- 6.3 keys the seam by device id. Today the saved cluster record holds two addresses and a time, and nothing that names a device (`sdk/IntoChat.Sdk.AI/Registry/SparkClusterStore.cs:9-12`). E9 adds the device id field; F15's desktop change is stacked on it.

Milestones (DESIGN.md section 8):

- F7 is in M1, and its check on a packaged Mac build may need the usage text from B8, which is in M2. F7 stays in M1; that one check is repeated after B8.
- F10 is in M1 (DESIGN.md section 8). It needs F7 and C-S1, both in M1, and lands after both. If it misses the first pre-release (A16a), that build uses a found cluster without asking, as today (fact 10).
- F2 (M1) gives A10 (M1) the head node's glibc version and CPU features. F2 waits on shell access; while it waits, A10 has no floor from the box.
- F16 (M2) carries two settings that H1a (M4) defines. F16 does not wait for H1a: it writes the lines under the names H's file gives, and H1a corrects them if they change.
- F18 (M2) sets the presence setting that E4b (M2) names; inside M2 the naming comes first. The proof on the box needs a build that holds E4b. The first pre-release (end of M1) does not hold it, so that one proof is made on a later build.
- F13's check on the box needs F18. Both are in M2; inside M2, F18 comes first.
- F4a is conditional on the owner's approval and may run after M2.

## Needs from other workstreams

Each line names the step on the other side.

**Workstream E (networking spine)**

- E2 (M1): a device id and a display name that a software package on the desktop can read, for F11a. Also the way a machine with no screen is given its display name, so that F18's site settings can carry it. Its test per launch path covers the paths that exist in M1; F18 adds the systemd path of the cluster's unit in the same form.
- E2a (M3): the file-backed peer store beside the key store, under the home that F18 sets (DESIGN.md 6.5).
- E3a (M3): the two-kernel test setup that F15's test runs on.
- E4 (M3): the tunnel, with the paired peer readable by a software package's routes, and with WebSocket and server-sent events carried end to end. The one client seam that returns an HTTP handler and a WebSocket connection for a device id, with no local port and no address. The count of requests per device per minute on every tunnel request, with the limit taken from the scope. The seam's connection attempt exposes the status and the headers of a refused upgrade, for the busy voice answer.
- E4a (M3): its list of address-trust sites names the resolver of F11 in place of the old check in `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs`. Kernel HTTP security for a kernel bound to the LAN (DESIGN.md 6.9).
- E4b (M2): the person-only check, and the name of the setting that makes a bare kernel write its presence file readable only by the user it runs as. F18's unit sets that setting. F adds no person-only handler; it relies on the check through E7a's commands.
- E7 (M3): the Mesh Devices screen bound, with the cluster as a peer row, and with these removed: the constant 142.5 tokens per second, the benchmark button and the "Share Idle GPU" toggle that only flips screen state (`software/intochat/mesh/Internal/MeshDevicesScreen.cs:35`, `:48`, `:209`, `:233`, `:363-374`).
- E7a (M3): opening a pairing window, pairing, scopes and revoking by commands on the box, run by the kernel's operating-system user, as is every person-only command there. Pairing the cluster always creates a shared box (DESIGN.md 6.2).
- E8 (M3): the scopes `compute.infer`, `compute.image` and `compute.voice` with per-peer limits; the way a route declares a scope; the way a package registers a scope as enforced.
- E9 (M3, lands together with F15): discovery by peer id, and the device id field in the saved cluster record. F15's first pull request, the scope declarations, lands before E9, and the rest of F15 after it. E9's proof is chat inference through the tunnel on the chat completions route that F15 declares. E9 does not edit `software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs`.
- E11 (M4): its result starts F15a.

**Workstream A (base)**

- A6 (M1): the SQLite store as the default, and a kernel that refuses to start when it would otherwise fall back to memory. F13 and F18 rely on it.
- A6a (M1): one kernel per home. The cluster runs the bare kernel, which has no lock of its own today.
- A7 (M1): one home resolver. F18 sets the home in the form it defines.
- A9 is a pointer to F18. A9a is dropped (DESIGN.md 6.13).
- A10 (M1): the native mesh library for linux-arm64 built into the kernel tarball job. A10 takes its glibc floor from the head node's glibc version and CPU features that F2 records. F15 needs the library.
- A11 (M2): the boot check of that tarball.
- A16a (end of M1): the first pre-release, on a preview channel, with the linux-arm64 kernel tarball and its checksum. F18 installs from it.
- A16 (M4): updates the cluster with F18's script and its state check. No self-update runs there. F18 does not wait for A16.
- A15 (M4): the corrections this workstream sends: the earlier plan's line about context 16,384 (fact 21), and any claim about the cluster in the vision and v2 documents. F5 rewrites its own report.
- F names no companion binary for the desktop bundles, and none of this workstream ships in them.

**Workstream B (UI kit and shell)**

- B1 (M1): the fixture helper. F14 adds its own cluster-card fixture state with it.
- B8 (M2): the Local Network usage text in the macOS runner (`ui/macos/Runner/Info.plist`).
- Nothing else. F14 checks in its own specs that the existing status pill and row controls cover the card's states, and asks B for no confirmation and no new variant.

**Workstream C (daily loop)**

- C-S1 (M1): the pane structure that the confirm rows (F10, M1) and the cluster card (F14, M2) are added through.
- C-S6: the neutral example address in the Settings and onboarding placeholders.
- C-S5: deletion of the Usage app and `ICompute`.
- C-A7a: the switch that turns command-line providers off. F18 sets it in the site settings example.
- Review by C's lane of every change this workstream makes in the assistant and settings packages. Each is made by F on top of C's latest wave, and C's Risks lists all of them:
  - F6: `software/intochat/assistant/Internal/Providers/IntoChatClusterDiscovery.cs`, `software/intochat/assistant/Internal/ModelRegistry.cs`;
  - F8: `software/intochat/assistant/Internal/ModelFabric.cs`;
  - F10: the two assistant files of F6, `software/intochat/settings/Internal/Panes/AiProvidersScreen.cs`, `software/intochat/settings/Internal/Panes/OnboardingScreen.cs`, `software/intochat/settings/Internal/Panes/OnboardingViewBuilder.cs`;
  - F11a: `software/intochat/assistant/AssistantSoftware.cs`;
  - F12a: `software/intochat/assistant/Internal/Providers/ProviderHttpClients.cs`, `software/intochat/assistant/Internal/TurnPipeline.cs`, and the busy sentence as shown in chat;
  - F14: the two assistant files of F6 and `software/intochat/settings/Internal/Panes/AiProvidersScreen.cs`;
  - F15: `software/intochat/assistant/Internal/Providers/IntoChatClusterDiscovery.cs`, `software/intochat/assistant/Internal/ModelFabric.cs`.
- C-A9 (M2): a chat longer than the route's context size is trimmed, or the person is told it is too long. F6 supplies the context size per model on the route; no code was found that trims to it today.
- C-A5: the default embedding model. The cluster serves no embeddings.
- C-A3d uses the bench tool and the result format of F1 and F2.

**Workstream D (honest apps)**

- D2 keeps the Mesh Devices screen hidden until E7.
- D5 (Calls): room for the "voice in use by" message from F12a.
- D3a deletes the Qdrant package. F18 removes the line in the unit file (`eng/spark/intochat-spark.service:27`); F owns the file.

**Workstream G (knowledge loop)**

- G11 (optional): its publish path on the cluster is a command run on the box that holds the presence token (DESIGN.md 6.6). It uses the home, the unit and the service user from F18 and F18a. F adds no route for it.

**Workstream H (storage on the cluster)**

- H uses the home folder and the unit that F18 sets, and backs up to the one kernel on the head node. Its quota and routes are outside F.
- H1a (M4): defines the disk floor and the store folder settings. F16's example site file carries both lines; F plans nothing else for storage.

**Owner or operator**

- Shell access on both boxes for F2, F2a, F2b, F3, F3a, F4, F4a, F5, F13, F17, F18, F18a, F15, F15a and F19, and the variable names of the cluster env file.
- Quiet windows for engine restarts.
- Two machines on the LAN for the last checks of F11a, F12a, F14 and F15.
- Nothing to decide about the third-party VPN: F18 writes its entry switched on in the existing cluster's site file, and F15a removes it (DESIGN.md 6.11).

## Changes in the reconciliation pass

### First pass

"R" numbers are the rulings of 2027-01-02 that followed the builder check and the consistency check. "Report" numbers are items of the consistency check; "builder" numbers are questions of the builder check.

| Where | Change | Behind it |
| :--- | :--- | :--- |
| Header | Added the "Read at" line with both commits. Renamed M2 to match section 8. Removed the note that F10 was in no milestone; stated where lettered steps sit. | R12, R16; report 2.7, 7.15 |
| Whole file | Bare file names replaced by repository-relative paths. | R12; report 5.5 |
| Goal | Stated that the cluster is one kernel, on the head node. | R7; builder 5 |
| "What changed because of DESIGN.md section 6" | Rewrote rows 6.1 to 6.5 and 6.9 to 6.11; added rows 6.6 and 6.13. | R1, R2, R4, R5, R7, R9, R10, R11, R13 |
| Experiment protocol | Removed the sentence that pointed at records outside the repository. Cut 2 no longer drops F19. The memory rule names the voice state that F3 sets. | R12, R14; report 2.3, 5.3 |
| In scope, Not in scope | Daily totals in; scope declarations in; the worker kernel, supervisor and self-update out; own-device marking and calls into a person's brain out; the Local Network text named as B8's; the release need named as A16a and A10. | R2, R7, R9, R10 |
| Steps | Stated the step count by size once, at the top of the section. F13 is M. F3a's title carries its rule. F15 needs a shell on the head node. | R10, R12, R14 |
| F7 | Named as the hardening of the UDP path that 6.9 gives F. The packaged-Mac check points at B8. | R9; report 1.13, 3.13 |
| F3, F3a | Voice on demand follows the 20 s rule; the owner's decision is no longer a dependency. | R14; builder 7 |
| F5 | The older plan is no longer edited here; its correction goes to A15. | R9; report 1.14 |
| F10 | Reworded as F's part of hardening the UDP path; "Depends on" names C-S1 in place of an agreement. | R9; report 1.13 |
| F11 | Loopback callers are agents; no route here is person-only; the resolver is the one address-trust site for E4a's list. | R1; builder 1 |
| F11a | Source is E2 in M1; the fallback by address is kept only for a slip. Brain id never sent. | R5; report 1.2, 2.9, 4.6; builder 4 |
| F12a | "Owner decision" replaced by decision 8; the edits in C's lane are made by F and reviewed by C's lane. | R9 (pattern for edits in another lane's files) |
| F13 | Rewritten: daily totals per device in the cluster kernel's state store, kept across restarts, no request log. Size S to M. Depends on A6; the check on the box needs F18. | R10; report 1.15 |
| F14 | Sample person name replaced by "Device A". Totals are daily. Visibility and caps follow decision 12. Mesh Devices named as E7's, with the cluster as a peer row. Fixture added in B1's format. | R9, R10, R12, R14; report 1.9, 5.2 |
| F17 | The runbook says only the head node runs a kernel and has a home. | R7 |
| F18 | Rewritten: head node only, bare kernel from the tarball, installs from A16a, state check in the update script, no wait for A16; says how the two majors from A's review are settled; A9a dropped; Qdrant line removed here; the command-line provider switch set. | R7, R13, R14; report 2.10, 3.4, 3.5, 4.7; builder 5, 6 |
| F18a | The service user is the user that runs E7a's command. | R1 |
| F15 | Rewritten: shared box; one peer; F15 owns every scope declaration and lands with E9; E4's seam is an HTTP handler and a WebSocket connection with no address; UDP no longer used for a paired cluster; pairing by E7a's command with the presence token; A10 named as a dependency. | R1, R2, R4, R7, R9; report 2.13, 3.3, 3.6, 3.15; builder 1, 3 |
| F15a | Runs after E11; deletes the UDP responder, the broadcast and the candidate record without a condition, because E9 replaced them. | R9, R11; report 1.12 |
| Review findings | Problems 1, 14, 15 and 17, missing steps 2, 9 and 10, cuts 3 and 6 updated; F13 added to the size table; the cross-workstream table extended with the items of the two checks. | R5, R9, R10, R14; report section 4 |
| Decisions for the owner | Mapped to decisions 1 to 12 of section 10. Questions 2, 5, 6 and 9 removed as settled. Two sentences that pointed at records outside the repository removed. | R7, R11, R12, R14; report 5.3; builder 7 |
| Calls the designer made | Usage and bare-kernel lines updated; a list of the calls made in this pass added. | R7, R10 |
| Risks | Identity, discovery, usage, release and macOS lines updated; the shell-on-the-box risk added; a list of places where section 6 meets code that does not fit yet, with paths; a list of milestone notes. | R5, R7, R10, R12, R16 |
| Needs from other workstreams | Every line names the step on the other side; A6a, A10, A11, A16a, B1, B8, C-A7a, D3a, E2a, E3a, E4a, E4b, E7a and G11 added or corrected. | R1, R5, R7, R9 |

### Second pass

A recheck after the first pass found places where two files did not meet. Rulings R17 to R48 settled each one, and R16 was amended. "Recheck" numbers are items of that recheck.

| Where | Change | Behind it |
| :--- | :--- | :--- |
| Header, step table, F10 | F10 moved from M2 to M1. Its row and its section moved up in build order, after F9. | R47; R16 as amended |
| Steps | Count restated: 28 steps, 6 small, 17 medium, 5 large, unchanged; steps per milestone given. | R12, R16 |
| Steps, stop rules | Said once that durations in days and weeks are sizes for planning, not promises. | R46; recheck 5.7 |
| Fact 24, sources 2 and 3, the verdict | "Real" and "already" used as a claim reworded. | R46, R12 |
| "What changed because of DESIGN.md section 6" | 6.3: the seam is keyed by device id. 6.5: key store. 6.6: the pairing window, the presence setting, the service user. 6.9: C's review of F's edits. 6.11: the VPN entry switched on by F18, removed at F15a. | R30, R19, R18, R33, R26, R21 |
| In scope, Not in scope | Trimming a long chat named as C-A9. No companion binary in a desktop bundle. H1a's two settings in the example site file. | R35, R38, R40 |
| F2 | Records the head node's glibc version and CPU features; A10 takes its floor from them. | R32; recheck 3.12, 7.5 |
| F6 | Supplies the context size per model that C-A9 trims against. Names C's review. | R35, R26; recheck 3.16, 3.4 |
| F7 | The 50 ms and 650 ms named as a test limit and an existing wait window. The check that waits for B8 stays as stated. | R46, R44; recheck 5.7, 4.4 |
| F8, F11a | Name C's review of the edit in the assistant package. | R26; recheck 3.4 |
| F10 | In M1. Names C's review of every edit in the assistant and settings packages. | R47, R26; recheck 3.4 |
| F11 | The VPN range is a visible entry in the site configuration and no default in code; switched on for the existing cluster, first in the unit's environment and from F18 in the site file. | R21; recheck 1.7 |
| F14 | Adds its own fixture state with B1's helper; checks control coverage itself. Names C's review. | R41, R26; recheck 3.22 |
| F16 | The example site file shows the VPN entry and carries H1a's disk floor and store folder. | R21, R40; recheck 3.21 |
| F18 | Sets the presence setting that E4b names. Adds the systemd path to E2's test per launch path. Writes the VPN entry switched on. "Key file" became "key store". Depends on F11, E2 and E4b. | R33, R45, R21, R19; recheck 3.13, 4.8, 7.5 |
| F18a | The presence file belongs to the service user; the runbook names that user for every person-only command on the box. | R33, R18 |
| F15 | "Peer id" became "device id" for the seam and the saved record. The order of landing around E9 is written out. E4's request count per device named. Names C's review. | R30, R29, R26; recheck 3.8, 3.4, 7.3 |
| F15a | The VPN entry also leaves the site file and the example. | R21 |
| Review findings | Problem 12 names C-A9. Two rows of the cross-workstream table updated. | R35, R30, R33 |
| Decisions for the owner | Question 2: F18 writes the VPN entry switched on; the operator is no longer asked. | R21 |
| Calls the designer made | A list of the calls made in this pass added. | R21, R30, R33, R40, R41, R47 |
| Risks | Added: the interim VPN line, the bench under E4's request count, C's review of seven steps, three places where a ruling meets code (presence setting, VPN entry, saved record), four milestone notes. | R21, R29, R26, R33, R30, R16, R32, R40, R47 |
| Needs from other workstreams | E2, E2a, E4, E4b, E7a, E9, A10, B1, C-S1 and the owner's VPN line corrected. Added: C-A9, the list of C's reviews, H1a, the line that F names no companion binary. Removed: the confirmation asked of B. | R19, R26, R30, R32, R33, R35, R38, R40, R41, R45 |

Rulings that do not touch this file: R17, R20, R22 to R25, R27, R28, R31, R34, R36, R37, R39, R42, R43 and R48.
