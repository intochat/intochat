import 'dart:async';
import 'dart:convert';

import 'package:flutter/foundation.dart';
import 'package:livekit_client/livekit_client.dart';

import '../domain/call_session.dart';
import '../domain/call_state.dart';
import '../domain/call_turn_policy.dart';
import 'call_gateway.dart';

part 'livekit_call_session_events.dart';

const String _kInoEventsTopic = 'ino.call.events';
const String _kInoControlTopic = 'ino.call.control';

final class LiveKitCallSession implements CallSession {
  LiveKitCallSession({
    required this.gateway,
    required this.conversationId,
    this.callTitle = 'Call',
    this.hostBrain,
    this.conversationHost,
    this.displayName,
    this.initialVideoEnabled = false,
  }) : _state = ValueNotifier(
         CallState(
           callTitle: callTitle,
           conversationId: conversationId,
           cameraEnabled: initialVideoEnabled,
           canToggleVideo: true,
           canScreenShare: true,
         ),
       );

  final CallGateway gateway;
  final String conversationId;
  final String callTitle;
  String? hostBrain;
  String? conversationHost;
  final String? displayName;
  final bool initialVideoEnabled;

  final ValueNotifier<CallState> _state;
  Room? _room;
  EventsListener<RoomEvent>? _listener;
  bool _disposed = false;
  final List<CallCaption> _captions = [];
  final List<CallToolActivity> _tools = [];
  String? _inoState;

  @override
  ValueListenable<CallState> get state => _state;

  @override
  bool get isDisposed => _disposed;

  Room? get room => _room;

  Future<void> connect({
    String? roomId,
    String? inviteCode,
    bool includeIno = true,
  }) async {
    if (_disposed) return;
    _emit(
      _state.value.copyWith(
        phase: CallPhase.connecting,
        includeIno: includeIno,
        clearError: true,
      ),
    );
    try {
      final ticket = inviteCode != null && inviteCode.isNotEmpty
          ? await gateway.joinByInvite(
              inviteCode: inviteCode,
              displayName: displayName,
            )
          : await gateway.joinCall(
              roomId: roomId ?? conversationId,
              conversationId: conversationId,
              displayName: displayName,
              includeIno: includeIno,
              hostBrain: hostBrain,
              conversationHost: conversationHost,
            );
      if (_disposed) return;
      hostBrain = ticket.hostBrain ?? hostBrain;
      conversationHost = ticket.conversationBrain ?? conversationHost;

      final room = Room(
        roomOptions: const RoomOptions(adaptiveStream: true, dynacast: true),
      );
      _room = room;
      _listener = room.createListener()
        ..on<RoomConnectedEvent>((_) => _sync(connectedNow: true))
        ..on<RoomReconnectingEvent>(
          (_) => _emit(_state.value.copyWith(phase: CallPhase.reconnecting)),
        )
        ..on<RoomReconnectedEvent>((_) => _sync())
        ..on<RoomDisconnectedEvent>((_) => _sync(ended: true))
        ..on<ParticipantConnectedEvent>((_) => _sync())
        ..on<ParticipantDisconnectedEvent>((_) => _sync())
        ..on<TrackSubscribedEvent>((_) => _sync())
        ..on<TrackUnsubscribedEvent>((_) => _sync())
        ..on<TrackMutedEvent>((_) => _sync())
        ..on<TrackUnmutedEvent>((_) => _sync())
        ..on<LocalTrackPublishedEvent>((_) => _sync())
        ..on<LocalTrackUnpublishedEvent>((_) => _sync())
        ..on<ActiveSpeakersChangedEvent>((_) => _sync())
        ..on<DataReceivedEvent>(_onData)
        ..on<TranscriptionEvent>(_onTranscription);

      await room.connect(ticket.serverUrl, ticket.token);
      if (_disposed) return;
      await room.startAudio();
      await room.localParticipant?.setMicrophoneEnabled(true);
      if (initialVideoEnabled) {
        await room.localParticipant?.setCameraEnabled(true);
      }
      _emit(
        _state.value.copyWith(
          roomId: ticket.roomName,
          canSummonIno: ticket.canSummonIno,
          connectedAt: DateTime.now(),
        ),
      );
      _sync();
    } catch (e) {
      if (!_disposed) {
        _emit(_state.value.copyWith(phase: CallPhase.failed, error: '$e'));
      }
    }
  }

  void _sync({bool connectedNow = false, bool ended = false}) {
    if (_disposed) return;
    final room = _room;
    if (room == null || ended) {
      _emit(_state.value.copyWith(phase: CallPhase.ended));
      return;
    }
    final list = <CallParticipant>[];
    final lp = room.localParticipant;
    if (lp != null) list.add(_mapParticipant(lp, isLocal: true));
    for (final rp in room.remoteParticipants.values) {
      list.add(_mapParticipant(rp, isLocal: false));
    }
    final phase = switch (room.connectionState) {
      ConnectionState.connected => CallPhase.connected,
      ConnectionState.reconnecting => CallPhase.reconnecting,
      ConnectionState.connecting => CallPhase.connecting,
      ConnectionState.disconnected => CallPhase.ended,
    };
    _emit(
      _state.value.copyWith(
        phase: phase,
        connectedAt: connectedNow ? DateTime.now() : _state.value.connectedAt,
        participants: List.unmodifiable(list),
        captions: List.unmodifiable(_captions),
        activeTools: List.unmodifiable(_tools),
        micEnabled: lp?.isMicrophoneEnabled() ?? false,
        cameraEnabled: lp?.isCameraEnabled() ?? false,
        screenSharing: lp?.isScreenShareEnabled() ?? false,
        agentPhase: _resolveAgentPhase(phase),
      ),
    );
  }

  @override
  Future<void> toggleMic() async {
    final lp = _room?.localParticipant;
    if (lp == null) return;
    await lp.setMicrophoneEnabled(!lp.isMicrophoneEnabled());
    _sync();
  }

  @override
  Future<void> toggleSpeakerMute() async {
    final next = !_state.value.speakerMuted;
    await AudioManager.instance.setSpeakerOutputPreferred(!next);
    _emit(_state.value.copyWith(speakerMuted: next));
  }

  @override
  Future<void> toggleCamera() async {
    final lp = _room?.localParticipant;
    if (lp == null) return;
    await lp.setCameraEnabled(!lp.isCameraEnabled());
    _sync();
  }

  @override
  Future<void> toggleScreenShare({
    String? sourceId,
    bool captureAudio = true,
  }) async {
    final lp = _room?.localParticipant;
    if (lp == null) return;
    final enable = !lp.isScreenShareEnabled();
    await lp.setScreenShareEnabled(
      enable,
      captureScreenAudio: captureAudio,
      screenShareCaptureOptions: sourceId != null
          ? ScreenShareCaptureOptions(sourceId: sourceId)
          : null,
    );
    _sync();
  }

  @override
  Future<void> interruptAssistant() async {
    final lp = _room?.localParticipant;
    if (lp == null) return;
    await lp.publishData(
      utf8.encode(jsonEncode({'type': 'interrupt'})),
      topic: _kInoControlTopic,
      reliable: true,
    );
  }

  @override
  Future<void> summonIno() async {
    final rid = _state.value.roomId;
    if (rid == null) return;
    await gateway.summonIno(
      roomId: rid,
      hostBrain: hostBrain,
      conversationHost: conversationHost,
      conversationId: conversationId,
    );
  }

  @override
  void clearError() => _emit(_state.value.copyWith(clearError: true));

  @override
  Future<void> disconnect() async {
    final rid = _state.value.roomId;
    await _listener?.dispose();
    _listener = null;
    await _room?.disconnect();
    await _room?.dispose();
    _room = null;
    if (rid != null) {
      unawaited(
        gateway
            .leaveCall(
              roomId: rid,
              hostBrain: hostBrain,
              conversationHost: conversationHost,
              conversationId: conversationId,
            )
            .catchError((_) {}),
      );
    }
    _emit(_state.value.copyWith(phase: CallPhase.ended));
  }

  @override
  void dispose() {
    if (_disposed) return;
    _disposed = true;
    unawaited(_listener?.dispose());
    unawaited(_room?.dispose());
    _state.dispose();
  }

  void _emit(CallState next) {
    if (!_disposed) _state.value = next;
  }
}
