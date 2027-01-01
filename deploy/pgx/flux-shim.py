"""
On-demand FLUX.1-schnell OpenAI /v1/images/generations shim (pgx-2:8003).
Spawns sd-cli per request so GPU/UMA usage is 0 GiB when idle.
"""
import asyncio
import base64
import os
import subprocess
import time
import uuid
from typing import Any

from fastapi import FastAPI, HTTPException, Request

SD_CLI = os.getenv("FLUX_SD_CLI", "/home/jeff/sd-cpp/build/bin/sd-cli")
MODEL_DIR = os.getenv("FLUX_MODEL_DIR", "/data/models/flux")
DIFFUSION_MODEL = os.path.join(MODEL_DIR, "flux1-schnell-Q4_0.gguf")
VAE_MODEL = os.path.join(MODEL_DIR, "ae.safetensors")
CLIP_L = os.path.join(MODEL_DIR, "clip_l.safetensors")
T5_XXL = os.path.join(MODEL_DIR, "t5xxl_fp8_e4m3fn.safetensors")

app = FastAPI(title="IntoChat PGX FLUX Shim", version="1.1.0")
_lock = asyncio.Lock()


def _read_meminfo_gib() -> dict[str, float]:
    info: dict[str, int] = {}
    with open("/proc/meminfo", "r", encoding="utf-8") as f:
        for line in f:
            parts = line.split(":", 1)
            if len(parts) == 2:
                val = parts[1].strip().split()[0]
                if val.isdigit():
                    info[parts[0]] = int(val)
    kib_to_gib = 1.0 / (1024.0 * 1024.0)
    total = info.get("MemTotal", 0) * kib_to_gib
    avail = info.get("MemAvailable", 0) * kib_to_gib
    swap_total = info.get("SwapTotal", 0) * kib_to_gib
    swap_free = info.get("SwapFree", 0) * kib_to_gib
    return {
        "total_gib": round(total, 1),
        "used_gib": round(max(0.0, total - avail), 1),
        "free_gib": round(avail, 1),
        "swap_used_gib": round(max(0.0, swap_total - swap_free), 2),
    }


@app.get("/health")
async def health() -> dict[str, Any]:
    ready = all(os.path.isfile(p) for p in (SD_CLI, DIFFUSION_MODEL, VAE_MODEL, CLIP_L, T5_XXL))
    return {"status": "ok" if ready else "missing_assets", "ready": ready, "memory": _read_meminfo_gib()}


@app.post("/v1/images/generations")
async def generate(request: Request) -> dict[str, Any]:
    body = await request.json()
    prompt = str(body.get("prompt") or "").strip()
    if not prompt:
        raise HTTPException(status_code=400, detail="prompt is required")

    size = str(body.get("size") or "512x512").lower().strip()
    width, height = 512, 512
    if "x" in size:
        w_s, h_s = size.split("x", 1)
        if w_s.isdigit() and h_s.isdigit():
            width = max(256, min(1536, (int(w_s) // 16) * 16))
            height = max(256, min(1536, (int(h_s) // 16) * 16))

    steps = max(1, min(12, int(body.get("steps") or 4)))
    out_path = f"/tmp/flux-{uuid.uuid4().hex}.png"
    cmd = [
        SD_CLI,
        "--diffusion-model", DIFFUSION_MODEL,
        "--vae", VAE_MODEL,
        "--clip_l", CLIP_L,
        "--t5xxl", T5_XXL,
        "-p", prompt,
        "-W", str(width),
        "-H", str(height),
        "--cfg-scale", "1.0",
        "--steps", str(steps),
        "--sampling-method", "euler",
        "--offload-to-cpu",
        "--clip-on-cpu",
        "--vae-tiling",
        "--flash-attn", "auto",
        "-o", out_path,
    ]

    async with _lock:
        try:
            proc = await asyncio.to_thread(
                subprocess.run,
                cmd,
                capture_output=True,
                text=True,
                timeout=180,
                check=False,
            )
            if proc.returncode != 0 or not os.path.isfile(out_path):
                raise HTTPException(status_code=500, detail=f"sd-cli failed ({proc.returncode}): {proc.stderr[-600:]}")
            with open(out_path, "rb") as f:
                b64 = base64.b64encode(f.read()).decode("ascii")
            return {"created": int(time.time()), "data": [{"b64_json": b64}]}
        finally:
            if os.path.exists(out_path):
                os.remove(out_path)
