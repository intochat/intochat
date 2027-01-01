"""
IntoChat PGX Cluster Gateway (pgx-1:8000)
Routes OpenAI-compatible chat, multimodal vision, and image generation across paired
Lenovo ThinkStation PGX (NVIDIA GB10 DGX Spark) nodes over 200GbE ConnectX-7 RoCE v2.
"""
import asyncio
from collections import deque
from contextlib import asynccontextmanager
import json
import os
import socket
import time
from typing import Any
from urllib.parse import quote

import httpx
import numpy as np
import sphn
import websockets
from fastapi import FastAPI, HTTPException, Request, Response, WebSocket, WebSocketDisconnect
from fastapi.responses import JSONResponse, StreamingResponse

VLLM_URL = os.getenv("PGX_VLLM_URL", "http://127.0.0.1:8001")
LLAMA_URL = os.getenv("PGX_LLAMA_URL", "http://127.0.0.1:8002")
FLUX_URL = os.getenv("PGX_FLUX_URL", "http://192.168.100.2:8003")
PERSONAPLEX_URL = os.getenv("PGX_PERSONAPLEX_URL", "http://192.168.100.2:8998")
PERSONAPLEX_WS_URL = os.getenv("PGX_PERSONAPLEX_WS_URL", "ws://192.168.100.2:8998")
GATEWAY_PORT = int(os.getenv("PGX_GATEWAY_PORT", "8000"))
DISCOVERY_PORT = int(os.getenv("PGX_DISCOVERY_PORT", "41234"))
DISCOVERY_MAGIC = b"INTOCHAT_SPARK_DISCOVER"

_client: httpx.AsyncClient | None = None
_metrics: deque[dict[str, Any]] = deque(maxlen=2000)


def _detect_lan_ip() -> str:
    explicit = os.getenv("PGX_PUBLIC_HOST", "").strip()
    if explicit:
        return explicit
    try:
        with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sock:
            sock.connect(("8.8.8.8", 80))
            ip = sock.getsockname()[0]
            if ip and not ip.startswith("127."):
                return ip
    except OSError:
        pass
    return "192.168.50.38"


def _voice_ws_url(host_header: str | None = None) -> str:
    if host_header:
        return f"ws://{host_header}/v1/voice/ws"
    return f"ws://{_detect_lan_ip()}:{GATEWAY_PORT}/v1/voice/ws"


class _SparkDiscoveryProtocol(asyncio.DatagramProtocol):
    def __init__(self, loop: asyncio.AbstractEventLoop) -> None:
        self._loop = loop
        self._transport: asyncio.DatagramTransport | None = None

    def connection_made(self, transport: asyncio.BaseTransport) -> None:
        self._transport = transport  # type: ignore[assignment]

    def datagram_received(self, data: bytes, addr: tuple[str, int]) -> None:
        if DISCOVERY_MAGIC in data:
            self._loop.create_task(self._reply(addr))

    async def _reply(self, addr: tuple[str, int]) -> None:
        if self._transport is None:
            return
        try:
            health_payload = await _compute_cluster_health()
            lan_ip = _detect_lan_ip()
            payload = json.dumps({
                "service": "intochat-pgx-spark",
                "gateway_url": f"http://{lan_ip}:{GATEWAY_PORT}/v1",
                "voice_ws_url": f"ws://{lan_ip}:{GATEWAY_PORT}/v1/voice/ws",
                "summary": health_payload.get("summary"),
                "backends": health_payload.get("backends"),
                "status": health_payload.get("status"),
            }).encode("utf-8")
            self._transport.sendto(payload, addr)
        except Exception:
            pass


@asynccontextmanager
async def _lifespan(_app: FastAPI):
    loop = asyncio.get_running_loop()
    transport = None
    try:
        transport, _ = await loop.create_datagram_endpoint(
            lambda: _SparkDiscoveryProtocol(loop),
            local_addr=("0.0.0.0", DISCOVERY_PORT),
            allow_broadcast=True,
        )
    except OSError:
        transport = None
    try:
        yield
    finally:
        if transport is not None:
            transport.close()
        global _client
        if _client is not None:
            await _client.aclose()
            _client = None


app = FastAPI(title="IntoChat PGX Spark Gateway", version="1.1.0", lifespan=_lifespan)


def _record_metric(entry: dict[str, Any]) -> None:
    _metrics.append(entry)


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


async def _compute_cluster_health(host_header: str | None = None) -> dict[str, Any]:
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
        "voice_ws_url": _voice_ws_url(host_header) if pp_res[0] else None,
    }


@app.get("/cluster/health")
async def cluster_health(request: Request) -> dict[str, Any]:
    return await _compute_cluster_health(request.headers.get("host"))


@app.get("/v1/models")
async def list_models(request: Request) -> dict[str, Any]:
    vllm_ok, llama_ok, flux_ok, pp_ok = await asyncio.gather(
        _probe(f"{VLLM_URL}/v1/models"),
        _probe(f"{LLAMA_URL}/v1/models"),
        _probe(f"{FLUX_URL}/health"),
        _probe(f"{PERSONAPLEX_URL}/"),
    )
    now = int(time.time())
    host_header = request.headers.get("host")
    voice_ws = _voice_ws_url(host_header) if pp_ok[0] else None
    models: list[dict[str, Any]] = []
    if vllm_ok[0]:
        models.append({"id": "deepseek-v4-flash", "object": "model", "created": now, "owned_by": "nvidia-pgx-tp2", "capabilities": ["chat", "tools", "reasoning"]})
        models.append({"id": "intochat/auto", "object": "model", "created": now, "owned_by": "intochat-spark", "capabilities": ["chat", "tools", "reasoning"]})
        models.append({"id": "intochat/deep", "object": "model", "created": now, "owned_by": "intochat-spark", "capabilities": ["chat", "tools", "reasoning"]})
    if llama_ok[0]:
        models.append({"id": "muse-glimmer-1.5-uncensored", "object": "model", "created": now, "owned_by": "pgx-1-llamacpp", "capabilities": ["chat", "vision", "tools", "uncensored"]})
        models.append({"id": "intochat/uncensored", "object": "model", "created": now, "owned_by": "intochat-spark", "capabilities": ["chat", "vision", "tools", "uncensored"]})
        models.append({"id": "intochat/vision", "object": "model", "created": now, "owned_by": "intochat-spark", "capabilities": ["chat", "vision", "tools", "uncensored"]})
    if flux_ok[0]:
        models.append({"id": "flux-schnell", "object": "model", "created": now, "owned_by": "pgx-2-sdcpp", "capabilities": ["image_generation"]})
    if pp_ok[0]:
        models.append({"id": "nvidia/personaplex-7b-v1", "object": "model", "created": now, "owned_by": "pgx-2-personaplex", "capabilities": ["voice_to_voice", "audio_in", "audio_out"], "voice_ws_url": voice_ws})
    return {"object": "list", "data": models, "voice_ws_url": voice_ws}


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
    resolved_model = str(payload.get("model") or requested)
    t0 = time.perf_counter()

    if stream:
        if "stream_options" not in payload:
            payload["stream_options"] = {"include_usage": True}
        req = client().build_request("POST", url, json=payload)
        resp = await client().send(req, stream=True)
        if resp.status_code >= 400:
            body = await resp.aread()
            await resp.aclose()
            _record_metric({
                "ts": time.time(),
                "endpoint": "/v1/chat/completions",
                "requested_model": requested,
                "model": resolved_model,
                "stream": True,
                "status": resp.status_code,
                "wall_ms": round((time.perf_counter() - t0) * 1000.0, 2),
                "ttft_ms": None,
                "prompt_tokens": 0,
                "completion_tokens": 0,
                "total_tokens": 0,
                "tok_per_sec": None,
                "tool_calls_count": 0,
                "tool_names": [],
            })
            return Response(content=body, status_code=resp.status_code, media_type="application/json")

        async def iter_sse():
            buf = ""
            first_tok_ts: float | None = None
            prompt_toks = 0
            comp_toks = 0
            total_toks = 0
            delta_chunks = 0
            tool_names_by_idx: dict[int, str] = {}
            try:
                async for chunk in resp.aiter_bytes():
                    now = time.perf_counter()
                    buf += chunk.decode("utf-8", errors="ignore")
                    while "\n" in buf:
                        line, buf = buf.split("\n", 1)
                        line = line.strip()
                        if not line.startswith("data:"):
                            continue
                        data_str = line[5:].strip()
                        if not data_str or data_str == "[DONE]":
                            continue
                        try:
                            ev = json.loads(data_str)
                        except Exception:
                            continue
                        usage = ev.get("usage")
                        if isinstance(usage, dict):
                            prompt_toks = int(usage.get("prompt_tokens") or prompt_toks)
                            comp_toks = int(usage.get("completion_tokens") or comp_toks)
                            total_toks = int(usage.get("total_tokens") or (prompt_toks + comp_toks))
                        for ch in ev.get("choices") or []:
                            delta = ch.get("delta") or {}
                            if delta.get("content") or delta.get("reasoning_content") or delta.get("tool_calls"):
                                if first_tok_ts is None:
                                    first_tok_ts = now
                                delta_chunks += 1
                            for tc in delta.get("tool_calls") or []:
                                idx = int(tc.get("index") or 0)
                                fn = (tc.get("function") or {}).get("name")
                                if fn:
                                    tool_names_by_idx[idx] = fn
                    yield chunk
            finally:
                await resp.aclose()
                end_ts = time.perf_counter()
                eff_comp = comp_toks if comp_toks > 0 else delta_chunks
                eff_total = total_toks if total_toks > 0 else (prompt_toks + eff_comp)
                decode_s = (end_ts - first_tok_ts) if first_tok_ts and eff_comp > 1 else (end_ts - t0)
                tok_s = round(eff_comp / max(decode_s, 1e-3), 2) if eff_comp > 0 else None
                _record_metric({
                    "ts": time.time(),
                    "endpoint": "/v1/chat/completions",
                    "requested_model": requested,
                    "model": resolved_model,
                    "stream": True,
                    "status": resp.status_code,
                    "wall_ms": round((end_ts - t0) * 1000.0, 2),
                    "ttft_ms": round((first_tok_ts - t0) * 1000.0, 2) if first_tok_ts else None,
                    "prompt_tokens": prompt_toks,
                    "completion_tokens": comp_toks,
                    "total_tokens": eff_total,
                    "tok_per_sec": tok_s,
                    "tool_calls_count": len(tool_names_by_idx),
                    "tool_names": [tool_names_by_idx[k] for k in sorted(tool_names_by_idx)],
                })

        return StreamingResponse(iter_sse(), status_code=resp.status_code, media_type="text/event-stream")

    resp = await client().post(url, json=payload)
    wall_s = max(time.perf_counter() - t0, 1e-3)
    p_tok, c_tok, tot_tok = 0, 0, 0
    tool_names: list[str] = []
    if resp.status_code < 400:
        try:
            body_json = resp.json()
            usage = body_json.get("usage") or {}
            p_tok = int(usage.get("prompt_tokens") or 0)
            c_tok = int(usage.get("completion_tokens") or 0)
            tot_tok = int(usage.get("total_tokens") or (p_tok + c_tok))
            for ch in body_json.get("choices") or []:
                msg = ch.get("message") or {}
                for tc in msg.get("tool_calls") or []:
                    fn = (tc.get("function") or {}).get("name")
                    if fn:
                        tool_names.append(fn)
        except Exception:
            pass
    _record_metric({
        "ts": time.time(),
        "endpoint": "/v1/chat/completions",
        "requested_model": requested,
        "model": resolved_model,
        "stream": False,
        "status": resp.status_code,
        "wall_ms": round(wall_s * 1000.0, 2),
        "ttft_ms": None,
        "prompt_tokens": p_tok,
        "completion_tokens": c_tok,
        "total_tokens": tot_tok,
        "tok_per_sec": round(c_tok / wall_s, 2) if c_tok > 0 else None,
        "tool_calls_count": len(tool_names),
        "tool_names": tool_names,
    })
    return Response(content=resp.content, status_code=resp.status_code, media_type="application/json")


@app.post("/v1/images/generations")
async def images_generations(request: Request) -> Response:
    payload = await request.json()
    t0 = time.perf_counter()
    try:
        resp = await client().post(f"{FLUX_URL}/v1/images/generations", json=payload, timeout=180.0)
        _record_metric({
            "ts": time.time(),
            "endpoint": "/v1/images/generations",
            "requested_model": str(payload.get("model") or "flux-schnell"),
            "model": "flux-schnell",
            "stream": False,
            "status": resp.status_code,
            "wall_ms": round((time.perf_counter() - t0) * 1000.0, 2),
            "ttft_ms": None,
            "prompt_tokens": 0,
            "completion_tokens": 0,
            "total_tokens": 0,
            "tok_per_sec": None,
            "tool_calls_count": 0,
            "tool_names": [],
        })
        return Response(content=resp.content, status_code=resp.status_code, media_type="application/json")
    except httpx.HTTPError as exc:
        raise HTTPException(status_code=503, detail=f"FLUX image backend unavailable: {exc}") from exc


@app.get("/cluster/metrics")
async def cluster_metrics(limit: int = 2000) -> dict[str, Any]:
    items = list(_metrics)[-max(1, min(limit, 2000)):]
    by_model: dict[str, dict[str, Any]] = {}
    for item in items:
        m = item["model"]
        agg = by_model.setdefault(m, {
            "requests": 0,
            "errors": 0,
            "prompt_tokens": 0,
            "completion_tokens": 0,
            "total_tokens": 0,
            "tool_calls": 0,
            "tok_per_sec_samples": [],
            "ttft_ms_samples": [],
        })
        agg["requests"] += 1
        if item["status"] >= 400:
            agg["errors"] += 1
        agg["prompt_tokens"] += item["prompt_tokens"]
        agg["completion_tokens"] += item["completion_tokens"]
        agg["total_tokens"] += item["total_tokens"]
        agg["tool_calls"] += item["tool_calls_count"]
        if item["tok_per_sec"] is not None:
            agg["tok_per_sec_samples"].append(item["tok_per_sec"])
        if item["ttft_ms"] is not None:
            agg["ttft_ms_samples"].append(item["ttft_ms"])

    summary: dict[str, Any] = {}
    for m, agg in by_model.items():
        tps = agg["tok_per_sec_samples"]
        ttft = agg["ttft_ms_samples"]
        summary[m] = {
            "requests": agg["requests"],
            "errors": agg["errors"],
            "prompt_tokens": agg["prompt_tokens"],
            "completion_tokens": agg["completion_tokens"],
            "total_tokens": agg["total_tokens"],
            "tool_calls": agg["tool_calls"],
            "mean_tok_per_sec": round(sum(tps) / len(tps), 2) if tps else None,
            "mean_ttft_ms": round(sum(ttft) / len(ttft), 2) if ttft else None,
        }

    return {
        "count": len(items),
        "total_prompt_tokens": sum(i["prompt_tokens"] for i in items),
        "total_completion_tokens": sum(i["completion_tokens"] for i in items),
        "total_tokens": sum(i["total_tokens"] for i in items),
        "total_tool_calls": sum(i["tool_calls_count"] for i in items),
        "by_model": summary,
        "entries": items,
    }


@app.post("/cluster/metrics/reset")
async def reset_cluster_metrics() -> dict[str, Any]:
    _metrics.clear()
    return {"reset": True, "count": 0}


def _resample_f32(samples: np.ndarray, src_rate: int, dst_rate: int) -> np.ndarray:
    if src_rate == dst_rate or len(samples) == 0:
        return samples
    target_len = max(1, int(round(len(samples) * (dst_rate / float(src_rate)))))
    src_idx = np.linspace(0.0, len(samples) - 1, num=target_len, dtype=np.float64)
    return np.interp(src_idx, np.arange(len(samples), dtype=np.float64), samples).astype(np.float32)


@app.websocket("/v1/voice/ws")
async def personaplex_voice_ws(websocket: WebSocket) -> None:
    await websocket.accept()
    voice = websocket.query_params.get("voice", "NATF2.pt")
    prompt = websocket.query_params.get("prompt", "You are Ino, a helpful personal AI assistant.")
    input_rate = max(8000, min(48000, int(websocket.query_params.get("input_rate", "24000") or "24000")))
    output_rate = max(8000, min(48000, int(websocket.query_params.get("output_rate", "24000") or "24000")))

    moshi_url = f"{PERSONAPLEX_WS_URL}/api/chat?voice_prompt={quote(voice)}&text_prompt={quote(prompt)}"
    opus_writer = sphn.OpusStreamWriter(24000)
    opus_reader = sphn.OpusStreamReader(24000)
    pcm_buffer = np.zeros(0, dtype=np.float32)
    frame_samples = 960  # 40 ms @ 24 kHz
    ready_event = asyncio.Event()

    try:
        async with websockets.connect(moshi_url, open_timeout=15.0, ping_interval=20.0, max_size=None) as upstream:
            async def pump_client_to_moshi() -> None:
                nonlocal pcm_buffer
                while True:
                    msg = await websocket.receive()
                    if msg.get("type") == "websocket.disconnect":
                        break
                    raw = msg.get("bytes")
                    if raw is not None and len(raw) >= 2:
                        pcm16 = np.frombuffer(raw, dtype="<i2").astype(np.float32) / 32768.0
                        pcm24 = _resample_f32(pcm16, input_rate, 24000)
                        pcm_buffer = np.concatenate((pcm_buffer, pcm24))
                        if len(pcm_buffer) > 48000 and not ready_event.is_set():
                            pcm_buffer = pcm_buffer[-48000:]
                        if ready_event.is_set():
                            while len(pcm_buffer) >= frame_samples:
                                chunk = pcm_buffer[:frame_samples]
                                pcm_buffer = pcm_buffer[frame_samples:]
                                ogg = opus_writer.append_pcm(chunk)
                                if ogg:
                                    await upstream.send(b"\x01" + ogg)
                    elif msg.get("text"):
                        try:
                            ctrl = json.loads(msg["text"])
                            if ctrl.get("type") == "stop":
                                break
                        except Exception:
                            pass

            async def pump_moshi_to_client() -> None:
                nonlocal pcm_buffer
                async for raw in upstream:
                    if not isinstance(raw, (bytes, bytearray)) or len(raw) == 0:
                        continue
                    kind = raw[0]
                    payload = raw[1:]
                    if kind == 0:
                        ready_event.set()
                        while len(pcm_buffer) >= frame_samples:
                            chunk = pcm_buffer[:frame_samples]
                            pcm_buffer = pcm_buffer[frame_samples:]
                            ogg = opus_writer.append_pcm(chunk)
                            if ogg:
                                await upstream.send(b"\x01" + ogg)
                        await websocket.send_json({"type": "ready", "sample_rate": output_rate})
                    elif kind == 1 and payload:
                        samples = opus_reader.append_bytes(bytes(payload))
                        if len(samples) > 0:
                            out_samples = _resample_f32(samples, 24000, output_rate)
                            pcm16 = np.clip(out_samples * 32767.0, -32768.0, 32767.0).astype("<i2").tobytes()
                            await websocket.send_bytes(pcm16)
                    elif kind == 2 and payload:
                        text = bytes(payload).decode("utf-8", errors="ignore")
                        if text:
                            await websocket.send_json({"type": "text", "text": text})

            t_in = asyncio.create_task(pump_client_to_moshi())
            t_out = asyncio.create_task(pump_moshi_to_client())
            done, pending = await asyncio.wait({t_in, t_out}, return_when=asyncio.FIRST_COMPLETED)
            for task in pending:
                task.cancel()
            for task in done:
                exc = task.exception()
                if exc and not isinstance(exc, (asyncio.CancelledError, WebSocketDisconnect, websockets.ConnectionClosed)):
                    raise exc
    except (WebSocketDisconnect, websockets.ConnectionClosed):
        pass
    except Exception as exc:
        try:
            await websocket.send_json({"type": "error", "message": str(exc)})
        except Exception:
            pass
