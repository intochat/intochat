"""Unit tests for the LiveKit `ino-voice` worker (`worker.py`).

Mocks `livekit` and `httpx` so tests run cleanly with standard library `unittest`
without requiring live Docker, LiveKit, or OpenAI connections.
"""

from __future__ import annotations

import asyncio
import importlib.util
import json
import sys
import types
import unittest
from pathlib import Path
from typing import Any


def _install_stubs() -> dict[str, Any]:
    """Install lightweight stubs for `livekit` and `httpx` before importing `worker.py`."""
    state: dict[str, Any] = {
        "sessions": [],
        "agents": [],
        "realtime_models": [],
    }

    # --- httpx stub ---
    httpx_mod = types.ModuleType("httpx")

    class FakeTimeout:
        def __init__(self, timeout: float, connect: float | None = None) -> None:
            self.timeout = timeout
            self.connect = connect

    class FakeAsyncClient:
        def __init__(self, *args: Any, **kwargs: Any) -> None:
            self.args = args
            self.kwargs = kwargs
            self.closed = False

        async def post(self, path: str, json: Any = None) -> Any:  # noqa: A002
            raise NotImplementedError(f"Unexpected real HTTP post to {path}")

        async def aclose(self) -> None:
            self.closed = True

    httpx_mod.Timeout = FakeTimeout  # type: ignore[attr-defined]
    httpx_mod.AsyncClient = FakeAsyncClient  # type: ignore[attr-defined]
    sys.modules["httpx"] = httpx_mod

    # --- livekit + livekit.rtc stub ---
    livekit_mod = types.ModuleType("livekit")
    rtc_mod = types.ModuleType("livekit.rtc")

    class ConnectionState:
        CONN_CONNECTED = 1
        CONN_DISCONNECTED = 0

    class DataPacket:
        def __init__(self, data: bytes, topic: str = "") -> None:
            self.data = data
            self.topic = topic

    class Room:
        pass

    rtc_mod.ConnectionState = ConnectionState  # type: ignore[attr-defined]
    rtc_mod.DataPacket = DataPacket  # type: ignore[attr-defined]
    rtc_mod.Room = Room  # type: ignore[attr-defined]
    livekit_mod.rtc = rtc_mod  # type: ignore[attr-defined]
    sys.modules["livekit"] = livekit_mod
    sys.modules["livekit.rtc"] = rtc_mod

    # --- livekit.agents stub ---
    agents_mod = types.ModuleType("livekit.agents")

    class AutoSubscribe:
        SUBSCRIBE_ALL = "subscribe_all"

    class RoomInputOptions:
        def __init__(self, video_enabled: bool = False) -> None:
            self.video_enabled = video_enabled

    class Agent:
        def __init__(self, instructions: str = "", tools: list[Any] | None = None) -> None:
            self.instructions = instructions
            self.tools = list(tools or [])
            state["agents"].append(self)

    class AgentSession:
        def __init__(self, **kwargs: Any) -> None:
            self.kwargs = kwargs
            self.handlers: dict[str, list[Any]] = {}
            self.started_with: dict[str, Any] | None = None
            self.greet_calls: list[dict[str, Any]] = []
            self.interrupt_count = 0
            self.commit_count = 0
            self.say_calls: list[str] = []
            self.has_commit_user_turn = True
            self.greet_error: Exception | None = None
            state["sessions"].append(self)

        def on(self, event_name: str):
            def decorator(fn: Any) -> Any:
                self.handlers.setdefault(event_name, []).append(fn)
                return fn

            return decorator

        def emit(self, event_name: str, ev: Any) -> None:
            for fn in self.handlers.get(event_name, []):
                fn(ev)

        async def start(self, **kwargs: Any) -> None:
            self.started_with = kwargs

        async def generate_reply(self, **kwargs: Any) -> None:
            self.greet_calls.append(kwargs)
            if self.greet_error is not None:
                raise self.greet_error

        def interrupt(self) -> None:
            self.interrupt_count += 1

        def commit_user_turn(self) -> None:
            self.commit_count += 1

        async def say(self, text: str) -> None:
            self.say_calls.append(text)

    class JobContext:
        pass

    class WorkerOptions:
        def __init__(self, entrypoint_fnc: Any, agent_name: str = "") -> None:
            self.entrypoint_fnc = entrypoint_fnc
            self.agent_name = agent_name

    class _Cli:
        @staticmethod
        def run_app(_opts: Any) -> None:
            pass

    def function_tool(*_args: Any, **_kwargs: Any):
        def decorator(fn: Any) -> Any:
            return fn

        return decorator

    agents_mod.Agent = Agent  # type: ignore[attr-defined]
    agents_mod.AgentSession = AgentSession  # type: ignore[attr-defined]
    agents_mod.AutoSubscribe = AutoSubscribe  # type: ignore[attr-defined]
    agents_mod.JobContext = JobContext  # type: ignore[attr-defined]
    agents_mod.RoomInputOptions = RoomInputOptions  # type: ignore[attr-defined]
    agents_mod.WorkerOptions = WorkerOptions  # type: ignore[attr-defined]
    agents_mod.cli = _Cli  # type: ignore[attr-defined]
    agents_mod.function_tool = function_tool  # type: ignore[attr-defined]
    sys.modules["livekit.agents"] = agents_mod

    # --- livekit.plugins stub ---
    plugins_mod = types.ModuleType("livekit.plugins")
    openai_mod = types.ModuleType("livekit.plugins.openai")
    openai_rt_mod = types.ModuleType("livekit.plugins.openai.realtime")

    class RealtimeModel:
        def __init__(self, model: str, voice: str) -> None:
            self.model = model
            self.voice = voice
            state["realtime_models"].append(self)

    openai_rt_mod.RealtimeModel = RealtimeModel  # type: ignore[attr-defined]
    openai_mod.realtime = openai_rt_mod  # type: ignore[attr-defined]
    openai_mod.STT = lambda **kw: ("stt", kw)  # type: ignore[attr-defined]
    openai_mod.TTS = lambda **kw: ("tts", kw)  # type: ignore[attr-defined]

    silero_mod = types.ModuleType("livekit.plugins.silero")

    class _Vad:
        @staticmethod
        def load() -> str:
            return "silero-vad"

    silero_mod.VAD = _Vad  # type: ignore[attr-defined]
    plugins_mod.openai = openai_mod  # type: ignore[attr-defined]
    plugins_mod.silero = silero_mod  # type: ignore[attr-defined]
    sys.modules["livekit.plugins"] = plugins_mod
    sys.modules["livekit.plugins.openai"] = openai_mod
    sys.modules["livekit.plugins.openai.realtime"] = openai_rt_mod
    sys.modules["livekit.plugins.silero"] = silero_mod

    return state


STUB_STATE = _install_stubs()

WORKER_PATH = Path(__file__).resolve().with_name("worker.py")
_SPEC = importlib.util.spec_from_file_location("ino_voice_worker", WORKER_PATH)
assert _SPEC and _SPEC.loader
worker = importlib.util.module_from_spec(_SPEC)
_SPEC.loader.exec_module(worker)


class FakeParticipant:
    def __init__(self, identity: str) -> None:
        self.identity = identity


class FakeLocalParticipant:
    def __init__(self) -> None:
        self.name: str | None = None
        self.published: list[tuple[str, dict[str, Any]]] = []

    async def set_name(self, name: str) -> None:
        self.name = name

    async def publish_data(self, data: bytes, reliable: bool = True, topic: str = "") -> None:
        _ = reliable
        self.published.append((topic, json.loads(data.decode("utf-8"))))


class FakeRoom:
    def __init__(self, name: str = "call-main", participants: list[FakeParticipant] | None = None) -> None:
        self.name = name
        self.metadata = ""
        self.local_participant = FakeLocalParticipant()
        self.remote_participants: dict[str, FakeParticipant] = {
            p.identity: p for p in (participants or [])
        }
        self.connection_state = worker.rtc.ConnectionState.CONN_CONNECTED
        self._handlers: dict[str, list[Any]] = {}

    def on(self, event_name: str):
        def decorator(fn: Any) -> Any:
            self._handlers.setdefault(event_name, []).append(fn)
            return fn

        return decorator

    def emit(self, event_name: str, *args: Any) -> None:
        for fn in list(self._handlers.get(event_name, [])):
            fn(*args)

    def add_participant(self, identity: str) -> FakeParticipant:
        p = FakeParticipant(identity)
        self.remote_participants[identity] = p
        self.emit("participant_connected", p)
        return p

    def disconnect(self) -> None:
        self.connection_state = worker.rtc.ConnectionState.CONN_DISCONNECTED
        self.emit("disconnected")


class FakeJob:
    def __init__(self, metadata: dict[str, Any]) -> None:
        self.metadata = json.dumps(metadata)


class FakeJobContext:
    def __init__(self, room: FakeRoom, metadata: dict[str, Any]) -> None:
        self.room = room
        self.job = FakeJob(metadata)
        self.connected_auto_subscribe: Any = None

    async def connect(self, auto_subscribe: Any = None) -> None:
        self.connected_auto_subscribe = auto_subscribe


class FakeKernelClient:
    def __init__(self) -> None:
        self.tool_calls: list[dict[str, Any]] = []
        self.brain_turns: list[dict[str, Any]] = []
        self.transcripts: list[dict[str, Any]] = []
        self.exchanges: list[dict[str, Any]] = []
        self.closed = False

    async def post_tool(self, payload: dict[str, Any]) -> dict[str, Any]:
        self.tool_calls.append(payload)
        return {"succeeded": True, "result": f"ok:{payload['toolName']}"}

    async def post_brain_turn(self, payload: dict[str, Any]) -> dict[str, Any]:
        self.brain_turns.append(payload)
        return {"succeeded": True, "replyText": "brain reply"}

    async def post_transcript(self, payload: dict[str, Any]) -> dict[str, Any]:
        self.transcripts.append(payload)
        return {"shouldRespond": False}

    async def post_exchange(self, payload: dict[str, Any]) -> dict[str, Any]:
        self.exchanges.append(payload)
        return {"recorded": True}

    async def aclose(self) -> None:
        self.closed = True


class WorkerP0Tests(unittest.IsolatedAsyncioTestCase):
    def setUp(self) -> None:
        STUB_STATE["sessions"].clear()
        STUB_STATE["agents"].clear()
        STUB_STATE["realtime_models"].clear()
        self._orig_kernel = worker.KernelClient
        self._orig_timeout = worker.HUMAN_JOIN_TIMEOUT_SECONDS
        self.kernel = FakeKernelClient()
        worker.KernelClient = lambda: self.kernel  # type: ignore[assignment]
        worker.HUMAN_JOIN_TIMEOUT_SECONDS = 2.0

    def tearDown(self) -> None:
        worker.KernelClient = self._orig_kernel
        worker.HUMAN_JOIN_TIMEOUT_SECONDS = self._orig_timeout

    async def test_one_to_one_waits_for_human_disables_video_greets_and_wires_error_pta_and_five_tools(self) -> None:
        room = FakeRoom("call-main", participants=[])
        ctx = FakeJobContext(
            room,
            {
                "brainId": "owner",
                "conversationId": "main",
                "roomId": "call-main",
                "includeIno": True,
                "videoEnabled": True,
                "voice": "coral",
            },
        )

        entry_task = asyncio.create_task(worker.entrypoint(ctx))
        await asyncio.sleep(0.02)

        # Agent-only participant must NOT wake the human gate.
        room.add_participant("agent-helper")
        await asyncio.sleep(0.02)
        self.assertEqual(len(STUB_STATE["sessions"]), 0)

        # Human joins -> session starts with video_enabled=False and initial greeting fires.
        room.add_participant("owner")
        await asyncio.sleep(0.05)

        self.assertEqual(len(STUB_STATE["sessions"]), 1)
        session = STUB_STATE["sessions"][0]
        self.assertIsNotNone(session.started_with)
        self.assertFalse(session.started_with["room_input_options"].video_enabled)
        self.assertEqual(len(session.greet_calls), 1)
        self.assertIn("Greet the user", session.greet_calls[0]["instructions"])

        # Listening state published AFTER human joined and session started.
        events = [payload for topic, payload in room.local_participant.published if topic == worker.EVENT_TOPIC]
        self.assertIn({"type": "state", "state": "listening"}, events)

        # @session.on("error") publishes an error DataPacket.
        session.emit("error", types.SimpleNamespace(error=RuntimeError("realtime auth failed")))
        await asyncio.sleep(0.02)
        events = [payload for topic, payload in room.local_participant.published if topic == worker.EVENT_TOPIC]
        self.assertIn({"type": "error", "message": "realtime auth failed"}, events)

        # 1:1 push_to_ask: active=True interrupts; active=False commits user turn.
        room.emit(
            "data_received",
            worker.rtc.DataPacket(json.dumps({"type": "push_to_ask", "active": True}).encode(), topic=worker.CONTROL_TOPIC),
        )
        self.assertEqual(session.interrupt_count, 1)

        room.emit(
            "data_received",
            worker.rtc.DataPacket(json.dumps({"type": "push_to_ask", "active": False}).encode(), topic=worker.CONTROL_TOPIC),
        )
        self.assertEqual(session.commit_count, 1)

        # All 5 curated tools + run_brain_turn are registered on the 1:1 Agent and invoke /ai/calls/worker/tool.
        agent = STUB_STATE["agents"][0]
        tools_by_name = {fn.__name__: fn for fn in agent.tools}
        expected_curated = {
            "personal_memory_search",
            "personal_memory_person_brief",
            "personal_memory_import_exports",
            "behavior_authoring_propose",
            "tasks_create",
        }
        self.assertTrue({"run_brain_turn", *expected_curated}.issubset(tools_by_name.keys()))

        self.assertEqual(await tools_by_name["personal_memory_search"]("Qdrant", person="Elena", limit=4), "ok:personal_memory_search")
        self.assertEqual(await tools_by_name["personal_memory_person_brief"]("elena@example.com"), "ok:personal_memory_person_brief")
        self.assertEqual(await tools_by_name["personal_memory_import_exports"]("cal.sqlite", "plaud.sqlite"), "ok:personal_memory_import_exports")
        self.assertEqual(await tools_by_name["behavior_authoring_propose"]("s1", "Tracker", "// src"), "ok:behavior_authoring_propose")
        self.assertEqual(await tools_by_name["tasks_create"]("Ship P0", "LiveKit fix"), "ok:tasks_create")

        called_names = [c["toolName"] for c in self.kernel.tool_calls]
        self.assertEqual(
            called_names,
            [
                "personal_memory_search",
                "personal_memory_person_brief",
                "personal_memory_import_exports",
                "behavior_authoring_propose",
                "tasks_create",
            ],
        )

        # Tool DataPackets emitted (running + done) and state: thinking emitted.
        events = [payload for topic, payload in room.local_participant.published if topic == worker.EVENT_TOPIC]
        self.assertTrue(any(e.get("type") == "tool" and e.get("name") == "tasks_create" and e.get("status") == "running" for e in events))
        self.assertTrue(any(e.get("type") == "tool" and e.get("name") == "tasks_create" and e.get("status") == "done" for e in events))
        self.assertTrue(any(e.get("type") == "state" and e.get("state") == "thinking" for e in events))

        room.disconnect()
        await entry_task
        self.assertTrue(self.kernel.closed)

    async def test_disconnect_before_human_joins_exits_cleanly(self) -> None:
        room = FakeRoom("call-empty", participants=[])
        ctx = FakeJobContext(room, {"brainId": "owner", "conversationId": "main", "roomId": "call-empty", "includeIno": True})

        entry_task = asyncio.create_task(worker.entrypoint(ctx))
        await asyncio.sleep(0.02)
        room.disconnect()
        await entry_task

        self.assertEqual(len(STUB_STATE["sessions"]), 0)
        self.assertTrue(self.kernel.closed)

    async def test_group_mode_wires_session_error_handler(self) -> None:
        room = FakeRoom("call-group", participants=[FakeParticipant("alice"), FakeParticipant("bob")])
        ctx = FakeJobContext(room, {"brainId": "owner", "conversationId": "room-1", "roomId": "call-group", "includeIno": True})

        entry_task = asyncio.create_task(worker.entrypoint(ctx))
        await asyncio.sleep(0.05)

        self.assertEqual(len(STUB_STATE["sessions"]), 1)
        session = STUB_STATE["sessions"][0]
        session.emit("error", RuntimeError("stt failed"))
        await asyncio.sleep(0.02)

        events = [payload for topic, payload in room.local_participant.published if topic == worker.EVENT_TOPIC]
        self.assertIn({"type": "error", "message": "stt failed"}, events)

        room.disconnect()
        await entry_task


if __name__ == "__main__":
    unittest.main()
