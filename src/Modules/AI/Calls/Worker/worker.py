"""LiveKit `ino-voice` agent worker for IntoChat.OS.

Handles 1:1 (OpenAI Realtime S2S + run_brain_turn tool) and Group (VAD+STT ->
Kernel wake-word/Push-to-Ask policy -> TTS reply) voice & video calls.
"""

from __future__ import annotations

import asyncio
import inspect
import json
import logging
import os
import uuid
from typing import Any

import httpx
from livekit import rtc
from livekit.agents import (
    Agent,
    AgentSession,
    AutoSubscribe,
    JobContext,
    RoomInputOptions,
    WorkerOptions,
    cli,
    function_tool,
)
from livekit.plugins import openai, silero

logging.basicConfig(level=logging.INFO)
logger = logging.getLogger("ino-voice")

EVENT_TOPIC = "ino.call.events"
CONTROL_TOPIC = "ino.call.control"
DEFAULT_REALTIME_MODEL = os.environ.get("OPENAI_REALTIME_MODEL", "gpt-realtime")
DEFAULT_VOICE = os.environ.get("OPENAI_REALTIME_VOICE", "alloy")
DEFAULT_STT_MODEL = os.environ.get("OPENAI_STT_MODEL", "gpt-4o-transcribe")
DEFAULT_TTS_MODEL = os.environ.get("OPENAI_TTS_MODEL", "gpt-4o-mini-tts")

INO_INSTRUCTIONS = (
    "You are Ino, a helpful voice assistant in IntoChat.OS. "
    "Keep spoken answers clear, natural, and concise. "
    "When the user asks to inspect memory, search the web, check files, "
    "or open/build apps, call the run_brain_turn tool."
)


class KernelClient:
    """HTTP client for IntoChat.OS Kernel worker callbacks."""

    def __init__(self) -> None:
        self.base_url = os.environ.get("INTOCHAT_KERNEL_URL", "http://host.docker.internal:5000").rstrip("/")
        self.worker_key = os.environ.get("INTOCHAT_CALL_WORKER_KEY", "dev-call-worker-key")
        self._client = httpx.AsyncClient(
            base_url=self.base_url,
            headers={"X-Call-Worker-Key": self.worker_key},
            timeout=httpx.Timeout(60.0, connect=10.0),
        )

    async def post_transcript(self, payload: dict[str, Any]) -> dict[str, Any]:
        resp = await self._client.post("/ai/calls/worker/transcript", json=payload)
        resp.raise_for_status()
        return resp.json()

    async def post_brain_turn(self, payload: dict[str, Any]) -> dict[str, Any]:
        resp = await self._client.post("/ai/calls/worker/brain-turn", json=payload)
        resp.raise_for_status()
        return resp.json()

    async def post_exchange(self, payload: dict[str, Any]) -> dict[str, Any]:
        resp = await self._client.post("/ai/calls/worker/exchange", json=payload)
        resp.raise_for_status()
        return resp.json() if resp.content else {}

    async def aclose(self) -> None:
        await self._client.aclose()


async def publish_event(room: rtc.Room, payload: dict[str, Any]) -> None:
    """Publish a UTF-8 JSON DataPacket on topic `ino.call.events`."""
    try:
        data = json.dumps(payload).encode("utf-8")
        await room.local_participant.publish_data(data, reliable=True, topic=EVENT_TOPIC)
    except Exception as exc:  # noqa: BLE001
        logger.warning("Failed to publish call event %s: %s", payload.get("type"), exc)


def count_humans(room: rtc.Room) -> int:
    """Count non-agent remote participants currently in the room."""
    count = 0
    for p in room.remote_participants.values():
        identity = (p.identity or "").lower()
        if identity.startswith("agent-"):
            continue
        count += 1
    return count


def build_room_input_options(video_enabled: bool = True) -> RoomInputOptions:
    """Enable video input if supported by the installed livekit-agents version."""
    sig = inspect.signature(RoomInputOptions.__init__)
    if "video_enabled" in sig.parameters:
        return RoomInputOptions(video_enabled=video_enabled)
    return RoomInputOptions()


def parse_metadata(ctx: JobContext) -> dict[str, Any]:
    raw = ""
    if ctx.job and ctx.job.metadata:
        raw = ctx.job.metadata
    elif ctx.room and ctx.room.metadata:
        raw = ctx.room.metadata
    if not raw:
        return {}
    try:
        parsed = json.loads(raw)
        return parsed if isinstance(parsed, dict) else {}
    except json.JSONDecodeError:
        logger.warning("Invalid JSON metadata: %s", raw)
        return {}


async def entrypoint(ctx: JobContext) -> None:
    meta = parse_metadata(ctx)
    brain_id = str(meta.get("brainId") or "owner")
    conversation_id = str(meta.get("conversationId") or "main")
    room_id = str(meta.get("roomId") or (ctx.room.name if ctx.room else "call-room"))
    include_ino = bool(meta.get("includeIno", True))
    video_enabled = bool(meta.get("videoEnabled", False))
    chat_model_id = str(meta.get("modelId") or "").strip() or None
    realtime_model = str(meta.get("realtimeModel") or DEFAULT_REALTIME_MODEL).strip() or DEFAULT_REALTIME_MODEL
    voice = str(meta.get("voice") or DEFAULT_VOICE).strip() or DEFAULT_VOICE
    stt_model = str(meta.get("sttModel") or DEFAULT_STT_MODEL).strip() or DEFAULT_STT_MODEL
    tts_model = str(meta.get("ttsModel") or DEFAULT_TTS_MODEL).strip() or DEFAULT_TTS_MODEL

    if not include_ino:
        logger.info("includeIno=false for room %s; exiting worker.", room_id)
        return

    await ctx.connect(auto_subscribe=AutoSubscribe.SUBSCRIBE_ALL)
    room = ctx.room
    try:
        await room.local_participant.set_name("Ino")
    except Exception:  # noqa: BLE001
        pass

    kernel = KernelClient()
    disconnected = asyncio.Event()
    push_to_ask_active = False
    last_heard_text = ""
    active_session: AgentSession | None = None

    @room.on("disconnected")
    def on_disconnected(*_args: Any) -> None:
        disconnected.set()

    @room.on("data_received")
    def on_data_received(packet: rtc.DataPacket) -> None:
        nonlocal push_to_ask_active
        if packet.topic != CONTROL_TOPIC:
            return
        try:
            msg = json.loads(packet.data.decode("utf-8"))
        except Exception:  # noqa: BLE001
            return
        msg_type = msg.get("type")
        if msg_type == "push_to_ask":
            push_to_ask_active = bool(msg.get("active", True))
            logger.info("push_to_ask=%s in room %s", push_to_ask_active, room_id)
        elif msg_type == "interrupt" and active_session is not None:
            logger.info("interrupt requested in room %s", room_id)
            try:
                active_session.interrupt()
            except Exception as exc:  # noqa: BLE001
                logger.warning("interrupt failed: %s", exc)

    human_count = count_humans(room)
    logger.info(
        "Joined room=%s brain=%s conversation=%s humanCount=%d video=%s model=%s realtime=%s voice=%s",
        room_id,
        brain_id,
        conversation_id,
        human_count,
        video_enabled,
        chat_model_id,
        realtime_model,
        voice,
    )

    def _assign_session(session: AgentSession) -> None:
        nonlocal active_session
        active_session = session

    def _reset_pta() -> None:
        nonlocal push_to_ask_active
        push_to_ask_active = False

    def _set_heard(text: str) -> None:
        nonlocal last_heard_text
        last_heard_text = text

    await publish_event(room, {"type": "state", "state": "listening"})

    try:
        if human_count <= 1:
            await _run_one_to_one_mode(
                ctx=ctx,
                room=room,
                kernel=kernel,
                brain_id=brain_id,
                conversation_id=conversation_id,
                room_id=room_id,
                chat_model_id=chat_model_id,
                realtime_model=realtime_model,
                voice=voice,
                video_enabled=video_enabled,
                set_session=_assign_session,
                get_push_to_ask=lambda: push_to_ask_active,
                reset_push_to_ask=_reset_pta,
                get_last_heard=lambda: last_heard_text,
                set_last_heard=_set_heard,
            )
        else:
            await _run_group_mode(
                ctx=ctx,
                room=room,
                kernel=kernel,
                brain_id=brain_id,
                conversation_id=conversation_id,
                room_id=room_id,
                chat_model_id=chat_model_id,
                stt_model=stt_model,
                tts_model=tts_model,
                voice=voice,
                video_enabled=video_enabled,
                set_session=_assign_session,
                get_push_to_ask=lambda: push_to_ask_active,
                reset_push_to_ask=_reset_pta,
            )
        # Keep the worker and KernelClient open until the LiveKit room disconnects.
        if room.connection_state != rtc.ConnectionState.CONN_DISCONNECTED:
            await disconnected.wait()
    except Exception as exc:  # noqa: BLE001
        logger.exception("ino-voice worker error in room %s", room_id)
        await publish_event(room, {"type": "error", "message": str(exc)})
        raise
    finally:
        await kernel.aclose()


async def _run_one_to_one_mode(
    *,
    ctx: JobContext,
    room: rtc.Room,
    kernel: KernelClient,
    brain_id: str,
    conversation_id: str,
    room_id: str,
    chat_model_id: str | None,
    realtime_model: str,
    voice: str,
    video_enabled: bool,
    set_session: Any,
    get_push_to_ask: Any,
    reset_push_to_ask: Any,
    get_last_heard: Any,
    set_last_heard: Any,
) -> None:
    """1:1 mode: OpenAI Realtime S2S with `run_brain_turn` function tool."""

    @function_tool()
    async def run_brain_turn(request: str) -> str:
        """Run an IntoChat.OS brain turn to inspect memory, search the web, check files, or open/build apps."""
        call_id = uuid.uuid4().hex[:12]
        label = request.strip()[:80] or "Running brain turn"
        await publish_event(
            room,
            {"type": "tool", "callId": call_id, "name": "run_brain_turn", "status": "running", "label": label},
        )
        await publish_event(room, {"type": "state", "state": "thinking"})
        try:
            payload: dict[str, Any] = {
                "brainId": brain_id,
                "conversationId": conversation_id,
                "roomId": room_id,
                "request": request,
                "callId": call_id,
            }
            if chat_model_id:
                payload["modelId"] = chat_model_id
            result = await kernel.post_brain_turn(payload)
            reply_text = str(result.get("replyText") or result.get("text") or "Done.")
            await publish_event(
                room,
                {"type": "tool", "callId": call_id, "name": "run_brain_turn", "status": "done", "label": label},
            )
            return reply_text
        except Exception as exc:  # noqa: BLE001
            await publish_event(
                room,
                {"type": "tool", "callId": call_id, "name": "run_brain_turn", "status": "failed", "label": str(exc)},
            )
            return f"Brain turn failed: {exc}"

    agent = Agent(instructions=INO_INSTRUCTIONS, tools=[run_brain_turn])
    session = AgentSession(
        llm=openai.realtime.RealtimeModel(
            model=realtime_model,
            voice=voice,
        ),
    )
    set_session(session)

    @session.on("agent_state_changed")
    def on_state_changed(ev: Any) -> None:
        state = str(getattr(ev, "new_state", "listening"))
        mapped = "speaking" if "speak" in state else ("thinking" if "think" in state else "listening")
        asyncio.create_task(publish_event(room, {"type": "state", "state": mapped}))

    @session.on("user_input_transcribed")
    def on_user_transcribed(ev: Any) -> None:
        text = str(getattr(ev, "transcript", "") or "").strip()
        is_final = bool(getattr(ev, "is_final", True))
        if not text:
            return
        turn_id = uuid.uuid4().hex[:12]
        asyncio.create_task(
            publish_event(
                room,
                {"type": "transcript", "speaker": "You", "text": text, "isFinal": is_final, "turnId": turn_id},
            )
        )
        if is_final:
            set_last_heard(text)
            pta = bool(get_push_to_ask())
            reset_push_to_ask()
            asyncio.create_task(
                kernel.post_transcript(
                    {
                        "roomId": room_id,
                        "brainId": brain_id,
                        "conversationId": conversation_id,
                        "speakerName": "You",
                        "transcript": text,
                        "humanCount": max(1, count_humans(room)),
                        "pushToAsk": pta,
                        "alreadySpokenByRealtime": True,
                        "turnId": turn_id,
                    }
                )
            )

    @session.on("conversation_item_added")
    def on_item_added(ev: Any) -> None:
        item = getattr(ev, "item", None)
        if item is None:
            return
        role = str(getattr(item, "role", ""))
        text = str(getattr(item, "text_content", "") or "").strip()
        if role != "assistant" or not text:
            return
        turn_id = uuid.uuid4().hex[:12]
        asyncio.create_task(
            publish_event(
                room,
                {"type": "transcript", "speaker": "Ino", "text": text, "isFinal": True, "turnId": turn_id},
            )
        )
        heard = str(get_last_heard() or "")
        asyncio.create_task(
            kernel.post_exchange(
                {
                    "brainId": brain_id,
                    "conversationId": conversation_id,
                    "heard": heard,
                    "reply": text,
                    "modelId": realtime_model,
                    "turnId": turn_id,
                }
            )
        )

    await session.start(
        room=room,
        agent=agent,
        room_input_options=build_room_input_options(video_enabled=video_enabled),
    )


async def _run_group_mode(
    *,
    ctx: JobContext,
    room: rtc.Room,
    kernel: KernelClient,
    brain_id: str,
    conversation_id: str,
    room_id: str,
    chat_model_id: str | None,
    stt_model: str,
    tts_model: str,
    voice: str,
    video_enabled: bool,
    set_session: Any,
    get_push_to_ask: Any,
    reset_push_to_ask: Any,
) -> None:
    """Group mode (>= 2 humans): VAD+STT -> Kernel policy -> speak only when shouldRespond == true."""

    agent = Agent(instructions=INO_INSTRUCTIONS)
    session = AgentSession(
        vad=silero.VAD.load(),
        stt=openai.STT(model=stt_model),
        tts=openai.TTS(model=tts_model, voice=voice),
    )
    set_session(session)

    @session.on("user_input_transcribed")
    def on_user_transcribed(ev: Any) -> None:
        text = str(getattr(ev, "transcript", "") or "").strip()
        is_final = bool(getattr(ev, "is_final", True))
        if not text:
            return
        speaker = str(getattr(ev, "speaker_name", None) or "Participant")
        turn_id = uuid.uuid4().hex[:12]
        asyncio.create_task(
            publish_event(
                room,
                {"type": "transcript", "speaker": speaker, "text": text, "isFinal": is_final, "turnId": turn_id},
            )
        )
        if not is_final:
            return

        async def _handle_utterance() -> None:
            pta = bool(get_push_to_ask())
            reset_push_to_ask()
            try:
                payload: dict[str, Any] = {
                    "roomId": room_id,
                    "brainId": brain_id,
                    "conversationId": conversation_id,
                    "speakerName": speaker,
                    "transcript": text,
                    "humanCount": max(2, count_humans(room)),
                    "pushToAsk": pta,
                    "alreadySpokenByRealtime": False,
                    "turnId": turn_id,
                }
                if chat_model_id:
                    payload["modelId"] = chat_model_id
                res = await kernel.post_transcript(payload)
                if res.get("shouldRespond") and res.get("replyText"):
                    reply_text = str(res["replyText"])
                    await publish_event(room, {"type": "state", "state": "speaking"})
                    await publish_event(
                        room,
                        {"type": "transcript", "speaker": "Ino", "text": reply_text, "isFinal": True, "turnId": turn_id},
                    )
                    await session.say(reply_text)
                    await publish_event(room, {"type": "state", "state": "listening"})
            except Exception as exc:  # noqa: BLE001
                logger.warning("Group transcript callback failed: %s", exc)
                await publish_event(room, {"type": "error", "message": str(exc)})

        asyncio.create_task(_handle_utterance())

    await session.start(
        room=room,
        agent=agent,
        room_input_options=build_room_input_options(video_enabled=video_enabled),
    )


if __name__ == "__main__":
    cli.run_app(
        WorkerOptions(
            entrypoint_fnc=entrypoint,
            agent_name="ino-voice",
        )
    )
