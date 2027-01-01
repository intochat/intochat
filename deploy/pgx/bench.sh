#!/usr/bin/env bash
set -euo pipefail

GATEWAY_URL="${1:-http://192.168.50.38:8000}"

echo "=== 1. Gateway /v1/models & /cluster/health ==="
curl -sf "$GATEWAY_URL/v1/models" | python3 -m json.tool
curl -sf "$GATEWAY_URL/cluster/health" | python3 -m json.tool

bench_chat() {
  local model="$1"
  local prompt="$2"
  python3 - "$GATEWAY_URL" "$model" "$prompt" <<'PY'
import json, sys, time, urllib.request

gw, model, prompt = sys.argv[1], sys.argv[2], sys.argv[3]
body = json.dumps({
    "model": model,
    "messages": [{"role": "user", "content": prompt}],
    "max_tokens": 256,
    "temperature": 0.2,
    "stream": True,
}).encode()
req = urllib.request.Request(f"{gw}/v1/chat/completions", data=body, headers={"Content-Type": "application/json"})
t0 = time.perf_counter()
ttft = None
chunks = 0
chars = 0
with urllib.request.urlopen(req, timeout=180) as resp:
    for raw in resp:
        line = raw.decode("utf-8", errors="ignore").strip()
        if not line.startswith("data: "):
            continue
        data = line[6:]
        if data == "[DONE]":
            break
        obj = json.loads(data)
        delta = (obj.get("choices") or [{}])[0].get("delta", {})
        txt = delta.get("content") or delta.get("reasoning_content") or ""
        if txt:
            if ttft is None:
                ttft = (time.perf_counter() - t0) * 1000.0
            chunks += 1
            chars += len(txt)
elapsed = time.perf_counter() - t0
gen_s = max(0.01, elapsed - ((ttft or 0.0) / 1000.0))
est_toks = max(chunks, int(round(chars / 4.0)))
print(f"{model}: TTFT={ttft or 0:.1f} ms | total={elapsed:.2f}s | chunks={chunks} (~{est_toks} toks) | decode={est_toks / gen_s:.1f} tok/s")
PY
}

echo "=== 2. Streaming Chat Benchmarks ==="
bench_chat "deepseek-v4-flash" "Explain how RDMA RoCE v2 tensor parallelism improves MoE LLM inference in 5 concise bullet points."
bench_chat "muse-glimmer-1.5-uncensored" "Summarize 5 practical security hardening checks for a private dual-node Linux AI cluster in bullet points."
