# Spark results

**No measured results exist yet.** The bench tool is written and was tried against a fake engine on loopback only. It has not run against the two boxes. Until a result folder is in this directory, no speed of the cluster is known from it, and no figure may be quoted as if it were.

One run is one folder, `<date>-<trial id>/`, and it is committed. A figure without a folder behind it is not reported.

## What a folder holds

| File | Holds |
| --- | --- |
| `config.json` | What was measured. The keys are fixed: `trial_id`, `flags`, `image_digests`, `engine_version`, `commit`, `bench_version`, `sampling_settings`. An unknown value is null. |
| `runs.jsonl` | One line per request: pass, prompt kind, streams, run (0 is the warm-up), status, time to first token, wall time, token counts from the usage block, decode and wall speed, whether a tool call parses, whether a quality task passed, whether the cell was contended, and the engine's draft counts over the cell. |
| `engine-before.json`, `engine-after.json` | The engine block of `/cluster/health` before the first cell and after the last one. |
| `memory.jsonl` | Memory, swap and memory pressure of both nodes, before and after each cell. `age_sec` is the age of the worker's figures. The gateway reads the worker every 15 seconds and keeps the last figures for as long as the worker does not answer. A line with an `age_sec` well above 15 says nothing about the worker at that moment: do not judge its memory pressure or swap by it. |
| `summary.md` | Tables made from `runs.jsonl` alone. |

Nothing private goes in: no secret, address, host name, user name, home path, prompt or answer text. Never add the rendered compose file or the env file. The tool takes flags from the compose file by name. It keeps a value only for a flag it knows, and writes `(not recorded)` for the others.

## What a run does

- **Matrix.** Five prompt kinds at 1, 2 and 4 streams, each with one warm-up and five measured runs, at most 512 output tokens and a fixed seed. Every prompt starts with a fresh marker, so the engine's prefix cache does not help.
- **Two passes.** `greedy` sends temperature 0. `chat` sends what the desktop's chat turn sends, which is no sampling setting at all, so the engine's own defaults hold.
- **Cached long prompt.** One cell that sends the same long prompt each time. It has its own table.
- **Quality.** 25 tasks at temperature 0, each with a rule that the tool checks: ten tool calls, ten questions, five code edits. A baseline runs the set three times, and its lowest pass count is the floor.
- **Engine alone.** A separate pass on the head node, straight at the engine over loopback, to tell engine time from gateway time. It has its own table and is never used to choose a setup. All other requests go through the gateway and queue like any caller's.

Decode speed is completion tokens divided by wall time less time to first token.

## Contended cells

A cell is marked, and its figures are left out, when the engine was busy before or after it, or when somebody else's request ran during it or in the ten minutes before it. The tool finds those requests in `/cluster/metrics`: a row that does not have the status and token counts of one of its own requests belongs to somebody else. A chat or an image that its caller stopped has a row too, with status 499.

A cell is also marked when the gateway has no row of one of the cell's own requests, for example after a gateway restart. Other callers' rows may be missing with it. The tool says so on the cell's line.

- Leave ten minutes between two runs. The requests of an earlier run count as somebody else's.

The tool cannot see these. Make sure that they do not happen:

- A voice call. The gateway writes no row for one.
- The start of Muse for somebody's request. The row covers the request from the moment Muse is up, and there is none when Muse does not start or the caller leaves before that.
- An image or a Muse request that is still running when the run ends. Its row comes too late. The engine's own gauges show a DeepSeek request in that case.
- Work that does not pass the gateway, other than a DeepSeek request that runs at the moment a cell starts or ends.

## How to run it

The gateway must be a build that reports the engine block in `/cluster/health`. It reads the engine every few seconds, and `age_sec` in its answer is the age of that read. Before and after each cell the tool waits for a read that is newer than the cell, so a run takes a few seconds more per cell.

```bash
# The matrix, through the gateway. --commit is the commit that the gateway on the head node was built from.
dotnet run eng/spark/bench/bench.cs -- run --gateway http://<head node>:8000 --trial T1 --commit <sha> --quality-runs 3

# The engine pass, on the head node, in a quiet window. It adds to the folder.
dotnet run eng/spark/bench/bench.cs -- engine --folder docs/reports/spark-results/<date>-T1

# Make summary.md again.
dotnet run eng/spark/bench/bench.cs -- summary --folder docs/reports/spark-results/<date>-T1
```

`--compose` names another compose file, and `--env-file` gives the values of variables in it. Without the SDK on the head node, publish the tool with `dotnet publish eng/spark/bench/bench.cs -r linux-arm64 --self-contained -o <folder>` and give it `--assets <the bench folder>`, where it finds its prompts.

Before any trial, two baseline runs in a row must differ by under 5% in median single-stream tokens per second. That check has not been made.
