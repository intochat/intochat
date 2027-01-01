"""
IntoChat PGX Cluster Gateway (pgx-1:8000)
Routes OpenAI-compatible chat, multimodal vision, and image generation across paired
Lenovo ThinkStation PGX (NVIDIA GB10 DGX Spark) nodes over 200GbE ConnectX-7 RoCE v2.
"""
import asyncio
import json
import os
import time
from typing import Any

import httpx
from fastapi import FastAPI, HTTPException, Request, Response
from fastapi.responses import JSONResponse, StreamingResponse

VLLM_URL = os.getenv("PGX_VLLM_URL", "http://127.0.0.1:8001")
LLAMA_URL = os.getenv("PGX_LLAMA_URL", "http://127.0.0.1:8002")
FLUX_URL = os.getenv("PGX_FLUX_URL", "http://192.168.100.2:8003")
PERSONAPLEX_URL = os.getenv("PGX_PERSONAPLEX_URL", "http://192.168.100.2:8998")

app = FastAPI(title="IntoChat PGX Spark Gateway", version="1.0.0")
_client: httpx.AsyncClient | None = None


def client() -> httpx.AsyncClient:
    global _client
    if _client is None:
        _client = httpx.AsyncClient(timeout=httpx.Timeout(connect=5.0, read=300.0, write=60.0, pool=10.0))
    return _client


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


def _has_image_content(payload: dict[str, Any]) -> bool:
    for msg in payload.get("messages") or []:
        content = msg.get("content")
        if isinstance(content, list):
            for part in content:
                if isinstance(part, dict) and part.get("type") in ("image_url", "input_image"):
                    return True
    return False


async def _probe(url: str) -> tuple[bool, dict[str, Any] | None]:
    try:
        r = await client().get(url, timeout=2.5)
        ok = r.status_code < 500
        data = None
        if r.headers.get("content-type", "").startswith("application/json"):
            try:
                data = r.json()
            except Exception:
                data = None
        return ok, data
    except Exception:
        return False, None


@app.get("/health")
async def health() -> dict[str, Any]:
    return {"status": "ok", "ts": int(time.time())}


@app.get("/cluster/health")
async def cluster_health() -> dict[str, Any]:
    vllm_ok, flux_res, llama_res, pp_res = await asyncio.gather(
        _probe(f"{VLLM_URL}/v1/models"),
        _probe(f"{FLUX_URL}/health"),
        _probe(f"{LLAMA_URL}/health"),
        _probe(f"{PERSONAPLEX_URL}/"),
    )
    pgx1_mem = _read_meminfo_gib()
    pgx2_mem = (flux_res[1] or {}).get("memory") if flux_res[0] and isinstance(flux_res[1], dict) else None

    total_gib = pgx1_mem["total_gib"] + (pgx2_mem["total_gib"] if pgx2_mem else 0.0)
    used_gib = pgx1_mem["used_gib"] + (pgx2_mem["used_gib"] if pgx2_mem else 0.0)
    swap_gib = pgx1_mem["swap_used_gib"] + (pgx2_mem["swap_used_gib"] if pgx2_mem else 0.0)

    backends = {
        "deepseek-v4-flash": vllm_ok[0],
        "muse-glimmer-1.5-uncensored": llama_res[0],
        "personaplex-7b": pp_res[0],
        "flux-schnell": flux_res[0],
    }
    up_count = sum(1 for v in backends.values() if v)
    mem_label = f"{used_gib:.0f}/{total_gib:.0f} GiB UMA" if pgx2_mem else f"{pgx1_mem['used_gib']:.0f}/{pgx1_mem['total_gib']:.0f} GiB pgx-1"
    summary = f"2x PGX Spark · {mem_label} · {up_count}/4 ready"
    return {
        "status": "ok" if up_count > 0 else "degraded",
        "summary": summary,
        "pgx1": pgx1_mem,
        "pgx2": pgx2_mem,
        "swap_used_gib": round(swap_gib, 2),
        "backends": backends,
    }


@app.get("/v1/models")
async def list_models() -> dict[str, Any]:
    vllm_ok, llama_ok, flux_ok, pp_ok = await asyncio.gather(
        _probe(f"{VLLM_URL}/v1/models"),
        _probe(f"{LLAMA_URL}/v1/models"),
        _probe(f"{FLUX_URL}/health"),
        _probe(f"{PERSONAPLEX_URL}/"),
    )
    now = int(time.time())
    models: list[dict[str, Any]] = []
    if vllm_ok[0]:
        models.append({"id": "deepseek-v4-flash", "object": "model", "created": now, "owned_by": "nvidia-pgx-tp2"})
        models.append({"id": "intochat/auto", "object": "model", "created": now, "owned_by": "intochat-spark"})
        models.append({"id": "intochat/deep", "object": "model", "created": now, "owned_by": "intochat-spark"})
    if llama_ok[0]:
        models.append({"id": "muse-glimmer-1.5-uncensored", "object": "model", "created": now, "owned_by": "pgx-1-llamacpp"})
        models.append({"id": "intochat/uncensored", "object": "model", "created": now, "owned_by": "intochat-spark"})
        models.append({"id": "intochat/vision", "object": "model", "created": now, "owned_by": "intochat-spark"})
    if flux_ok[0]:
        models.append({"id": "flux-schnell", "object": "model", "created": now, "owned_by": "pgx-2-sdcpp"})
    if pp_ok[0]:
        models.append({"id": "nvidia/personaplex-7b-v1", "object": "model", "created": now, "owned_by": "pgx-2-personaplex"})
    return {"object": "list", "data": models}


@app.post("/v1/chat/completions")
async def chat_completions(request: Request) -> Response:
    payload = await request.json()
    requested = str(payload.get("model") or "intochat/auto").strip()
    lower = requested.lower()

    if _has_image_content(payload) or lower in ("muse-glimmer-1.5-uncensored", "muse-glimmer-1.5", "intochat/uncensored", "intochat/vision"):
        upstream_base = LLAMA_URL
        payload["model"] = "muse-glimmer-1.5-uncensored"
    elif lower in ("deepseek-v4-flash", "intochat/auto", "intochat/fast", "intochat/spark", "intochat/deep"):
        vllm_ok, _ = await _probe(f"{VLLM_URL}/v1/models")
        if vllm_ok:
            upstream_base = VLLM_URL
            payload["model"] = "deepseek-v4-flash"
        else:
            upstream_base = LLAMA_URL
            payload["model"] = "muse-glimmer-1.5-uncensored"
    else:
        upstream_base = LLAMA_URL if "muse" in lower or "gguf" in lower else VLLM_URL

    url = f"{upstream_base}/v1/chat/completions"
    stream = bool(payload.get("stream"))
    if stream:
        req = client().build_request("POST", url, json=payload)
        resp = await client().send(req, stream=True)
        if resp.status_code >= 400:
            body = await resp.aread()
            await resp.aclose()
            return Response(content=body, status_code=resp.status_code, media_type="application/json")

        async def iter_sse():
            try:
                async for chunk in resp.aiter_bytes():
                    yield chunk
            finally:
                await resp.aclose()

        return StreamingResponse(iter_sse(), status_code=resp.status_code, media_type="text/event-stream")

    resp = await client().post(url, json=payload)
    return Response(content=resp.content, status_code=resp.status_code, media_type="application/json")


@app.post("/v1/images/generations")
async def images_generations(request: Request) -> Response:
    payload = await request.json()
    try:
        resp = await client().post(f"{FLUX_URL}/v1/images/generations", json=payload, timeout=180.0)
        return Response(content=resp.content, status_code=resp.status_code, media_type="application/json")
    except httpx.HTTPError as exc:
        raise HTTPException(status_code=503, detail=f"FLUX image backend unavailable: {exc}") from exc
