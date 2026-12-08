"""Stateless HTTP file-staging + MCP reverse proxy for ArtCraft MCP containers."""

import asyncio
import os
import shutil
import subprocess
import sys
from pathlib import Path

import httpx
import uvicorn
from starlette.applications import Starlette
from starlette.requests import Request
from starlette.responses import PlainTextResponse, Response, StreamingResponse
from starlette.routing import Route

WORK_ROOT = Path("/work").resolve()
MCP_UPSTREAM = "http://127.0.0.1:8001"
_client: httpx.AsyncClient | None = None


def _safe_stage_path(job: str, filename: str | None = None) -> Path:
    if not job or any(c in job for c in ("/", "\\", "..")):
        raise ValueError("Invalid job id.")
    job_dir = (WORK_ROOT / job).resolve()
    if job_dir.parent != WORK_ROOT:
        raise ValueError("Invalid job path.")
    if filename is None:
        return job_dir
    clean_name = Path(filename).name
    if not clean_name or clean_name in (".", ".."):
        raise ValueError("Invalid filename.")
    target = (job_dir / clean_name).resolve()
    if target.parent != job_dir:
        raise ValueError("Invalid file path.")
    return target


async def status(_: Request) -> Response:
    return PlainTextResponse("ok")


async def stage_put(request: Request) -> Response:
    job = request.path_params["job"]
    filename = request.path_params["filename"]
    try:
        target = _safe_stage_path(job, filename)
    except ValueError as err:
        return PlainTextResponse(str(err), status_code=400)
    target.parent.mkdir(parents=True, exist_ok=True)
    body = await request.body()
    target.write_bytes(body)
    return PlainTextResponse(str(target), status_code=200)


async def stage_delete(request: Request) -> Response:
    job = request.path_params["job"]
    try:
        job_dir = _safe_stage_path(job)
    except ValueError as err:
        return PlainTextResponse(str(err), status_code=400)
    if job_dir.exists():
        shutil.rmtree(job_dir, ignore_errors=True)
    return PlainTextResponse("deleted", status_code=200)


async def proxy_mcp(request: Request) -> Response:
    assert _client is not None
    upstream_url = f"{MCP_UPSTREAM}{request.url.path}"
    if request.url.query:
        upstream_url += f"?{request.url.query}"
    headers = {k: v for k, v in request.headers.items() if k.lower() not in ("host", "content-length")}
    body = await request.body()
    req = _client.build_request(request.method, upstream_url, headers=headers, content=body)
    resp = await _client.send(req, stream=True)
    resp_headers = {k: v for k, v in resp.headers.items() if k.lower() not in ("transfer-encoding", "content-encoding", "content-length")}

    async def stream_body():
        try:
            async for chunk in resp.aiter_raw():
                yield chunk
        finally:
            await resp.aclose()

    return StreamingResponse(stream_body(), status_code=resp.status_code, headers=resp_headers)


async def lifespan(app: Starlette):
    global _client
    _client = httpx.AsyncClient(timeout=httpx.Timeout(120.0, connect=10.0))
    proc = subprocess.Popen(
        [
            "mcp-proxy",
            "--host", "127.0.0.1",
            "--port", "8001",
            "--",
            "craft-cli", "mcp",
            "--automation-read-root", str(WORK_ROOT),
            "--automation-write-root", str(WORK_ROOT),
        ],
        stdout=sys.stdout,
        stderr=sys.stderr,
    )
    await asyncio.sleep(0.5)
    try:
        yield
    finally:
        proc.terminate()
        try:
            proc.wait(timeout=5)
        except subprocess.TimeoutExpired:
            proc.kill()
        if _client is not None:
            await _client.aclose()


app = Starlette(
    routes=[
        Route("/status", status, methods=["GET"]),
        Route("/stage/{job}/{filename}", stage_put, methods=["PUT"]),
        Route("/stage/{job}", stage_delete, methods=["DELETE"]),
        Route("/mcp", proxy_mcp, methods=["GET", "POST", "DELETE", "OPTIONS"]),
        Route("/mcp/{path:path}", proxy_mcp, methods=["GET", "POST", "DELETE", "OPTIONS"]),
        Route("/sse", proxy_mcp, methods=["GET", "POST"]),
        Route("/messages", proxy_mcp, methods=["POST"]),
        Route("/messages/{path:path}", proxy_mcp, methods=["POST"]),
    ],
    lifespan=lifespan,
)

if __name__ == "__main__":
    uvicorn.run(app, host="0.0.0.0", port=int(os.environ.get("PORT", "8000")), log_level="warning")
