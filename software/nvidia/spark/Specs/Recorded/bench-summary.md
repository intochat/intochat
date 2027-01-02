# Bench summary

Made from `runs.jsonl` alone. A figure is a median over the measured requests; the warm-up run and failed requests are left out.
Decode speed is completion tokens over the time after the first token. Wall speed is completion tokens over the whole request.
Total speed is the completion tokens of all streams of one run over its slowest request. A contended cell shows no figures.

## Temperature 0

Median single-stream decode speed: 443.9 tokens per second over 10 requests.

| Prompt | Streams | Requests | Failed | Tool calls that do not parse | First token ms | Decode tok/s | Wall tok/s | Total tok/s | Drafts accepted | Mean accepted length |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| short-prose | 1 | 5 | 0 | 0 | 22.5 | 417.4 | 290.2 | 290.2 | 50.0% | 2.00 |
| short-prose | 2 | 10 | 0 | 0 | 22.2 | 349.5 | 254.0 | 508.0 | 50.0% | 2.00 |
| short-prose | 4 | 20 | 1 | 0 | 22.6 | 281.1 | 215.7 | 861.6 | 50.0% | 2.00 |
| tool-call | 1 | 5 | 0 | 0 | 21.4 | 467.8 | 316.9 | 316.9 | 50.0% | 2.00 |

## Settings of the desktop's chat turn

Median single-stream decode speed: 463.3 tokens per second over 5 requests.

| Prompt | Streams | Requests | Failed | Tool calls that do not parse | First token ms | Decode tok/s | Wall tok/s | Total tok/s | Drafts accepted | Mean accepted length |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| short-prose | 1 | 5 | 0 | 0 | 21.4 | 463.3 | 315.7 | 315.7 | 50.0% | 2.00 |

## Cached long prompt

The same prompt each time, so the engine's prefix cache holds it. Every prompt of the other tables starts with a fresh marker, except the quality tasks.

Median single-stream decode speed: 181.5 tokens per second over 5 requests.

| Prompt | Streams | Requests | Failed | Tool calls that do not parse | First token ms | Decode tok/s | Wall tok/s | Total tok/s | Drafts accepted | Mean accepted length |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| long-prose | 1 | 5 | 0 | 0 | 92.8 | 181.5 | 106.4 | 106.4 | 50.0% | 2.00 |

## Engine alone

Straight at the engine over loopback, without the gateway. It tells engine time from gateway time and is never used to choose a setup.

Median single-stream decode speed: 457.6 tokens per second over 5 requests.

| Prompt | Streams | Requests | Failed | Tool calls that do not parse | First token ms | Decode tok/s | Wall tok/s | Total tok/s | Drafts accepted | Mean accepted length |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| short-prose | 1 | 5 | 0 | 0 | 21.4 | 457.6 | 312.1 | 312.1 | 50.0% | 2.00 |
| short-prose | 2 | 10 | 0 | 0 | contended | | | | | |

## Quality tasks

| Run | Passed | Tasks | Tool calls that do not parse | Tasks not passed |
| ---: | ---: | ---: | ---: | --- |
| 1 | 24 | 25 | 1 | tool-08 |
| 2 | 24 | 25 | 1 | tool-08 |
| 3 | 24 | 25 | 1 | tool-08 |

Lowest pass count over 3 run(s): 24. A baseline needs three runs; this count is then its floor.
