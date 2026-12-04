import 'dart:async';
import 'dart:convert';

import 'package:flutter/foundation.dart';
import 'package:livekit_client/livekit_client.dart';

import 'call_api.dart';

/// DataChannel topic used by the `ino-voice` worker for live events.
const String kInoCallEventsTopic = 'ino.call.events';

/// DataChannel topic used by the client to send control commands to `ino-voice`.
const String kInoCallControlTopic = 'ino.call.control';

/// Returns true when [participant] is the Ino voice agent participant.
bool isInoParticipant(Participant participant) =>
    isInoIdentity(participant.identity);

/// Returns true when [identity] identifies the Ino voice agent.
bool isInoIdentity(String identity) =>
    identity == 'agent-ino' || identity.startsWith('agent-');

/// Live caption / transcript entry shown during a call.
@immutable
final class CallCaptionEntry {
  const CallCaptionEntry({
    required this.turnId,
    required this.speaker,
    required this.text,
    required this.isFinal,
  });

  final String turnId;
  final String speaker;
  final String text;
  final bool isFinal;

  CallCaptionEntry copyWith({
    String? turnId,
    String? speaker,
    String? text,
    bool? isFinal,
  }) {
    return CallCaptionEntry(
      turnId: turnId ?? this.turnId,
      speaker: speaker ?? this.speaker,
      text: text ?? this.text,
      isFinal: isFinal ?? this.isFinal,
    );
  }
}

/// Live tool activity chip emitted by `ino-voice` over `ino.call.events`.
@immutable
final class CallToolActivity {
  const CallToolActivity({
    required this.callId,
    required this.name,
    required this.status,
    required this.label,
  });

  final String callId;
  final String name;
  final String status;
  final String label;

  CallToolActivity copyWith({
    String? callId,
    String? name,
    String? status,
    String? label,
  }) {
    return CallToolActivity(
      callId: callId ?? this.callId,
      name: name ?? this.name,
      status: status ?? this.status,
      label: label ?? this.label,
    );
  }
}

/// Optional test seam for publishing DataChannel payloads without a live room.
typedef CallDataPublisher = Future<void> Function(
  List<int> data, {
  String? topic,
  bool? reliable,
});

/// Controller for peer and group audio/video calls over LiveKit.
class LiveKitCallController extends ChangeNotifier {
  LiveKitCallController({
    required this.api,
    required this.conversationId,
    this.initialVideoEnabled = true,
    this.displayName,
    this.dataPublisher,
  });

  final CallApi api;
  final String conversationId;
  final bool initialVideoEnabled;
  final String? displayName;
  final CallDataPublisher? dataPublisher;

  Room? _room;
  EventsListener<RoomEvent>? _listener;
  String? _roomId;
  bool _disposed = false;
  bool _connecting = false;
  bool _reconnecting = false;
  bool _micEnabled = true;
  bool _cameraEnabled = true;
  bool _canPlaybackAudio = true;
  CameraPosition _cameraPosition = CameraPosition.front;
  String? _error;

  // Ino live state, captions, tools & dispatch diagnostics.
  bool _includeIno = false;
  bool _agentDispatched = false;
  String? _agentDispatchError;
  String? _inoState;
  String? _inoError;
  bool _pushToAskActive = false;
  final List<CallCaptionEntry> _captions = <CallCaptionEntry>[];
  final List<CallToolActivity> _activeTools = <CallToolActivity>[];

  Room? get room => _room;
  String? get roomId => _roomId;
  bool get isDisposed => _disposed;
  bool get isConnecting => _connecting;
  bool get isReconnecting => _reconnecting;
  bool get isConnected => _room?.connectionState == ConnectionState.connected;
  bool get isMicEnabled => _micEnabled;
  bool get isCameraEnabled => _cameraEnabled;
  bool get canPlaybackAudio => _canPlaybackAudio;
  CameraPosition get cameraPosition => _cameraPosition;
  String? get error => _error;

  bool get includeIno => _includeIno;
  bool get agentDispatched => _agentDispatched;
  String? get agentDispatchError => _agentDispatchError;
  String? get inoState => _inoState;
  String? get inoError => _inoError;
  bool get pushToAskActive => _pushToAskActive;
  List<CallCaptionEntry> get captions => List.unmodifiable(_captions);
  List<CallToolActivity> get activeTools => List.unmodifiable(_activeTools);

  LocalParticipant? get localParticipant => _room?.localParticipant;

  List<RemoteParticipant> get remoteParticipants =>
      _room?.remoteParticipants.values.toList(growable: false) ?? const [];

  RemoteParticipant? get inoParticipant {
    for (final p in remoteParticipants) {
      if (isInoParticipant(p)) return p;
    }
    return null;
  }

  bool get isInoConnected => inoParticipant != null;

  List<Participant> get allParticipants {
    final local = localParticipant;
    return [
      ?local,
      ...remoteParticipants,
    ];
  }

  void _safeNotify() {
    if (!_disposed) {
      notifyListeners();
    }
  }

  /// Starts or joins a LiveKit peer/group call room.
  Future<void> connect({
    String? roomId,
    bool includeIno = false,
    String? mode,
  }) async {
    if (_disposed || _connecting || isConnected) return;

    _connecting = true;
    _includeIno = includeIno;
    _error = null;
    _inoError = null;
    _agentDispatched = false;
    _agentDispatchError = null;
    _cameraEnabled = initialVideoEnabled;
    _safeNotify();

    try {
      String resolvedRoomId;
      if (roomId != null && roomId.trim().isNotEmpty) {
        resolvedRoomId = roomId.trim();
      } else {
        final plan = await api.startCall(
          conversationId: conversationId,
          mode: mode,
          includeIno: includeIno,
          videoEnabled: initialVideoEnabled,
        );
        if (_disposed) return;
        if (plan.roomId == null || plan.roomId!.isEmpty) {
          throw StateError(
            plan.unavailableReason ?? 'Server did not return a peer room ID.',
          );
        }
        resolvedRoomId = plan.roomId!;
      }

      if (_disposed) return;
      _roomId = resolvedRoomId;
      final ticket = await api.joinCall(
        roomId: resolvedRoomId,
        conversationId: conversationId,
        displayName: displayName,
        includeIno: includeIno,
      );
      if (_disposed) return;

      _agentDispatched = ticket.agentDispatched;
      _agentDispatchError = ticket.agentDispatchError;

      final room = Room(
        roomOptions: const RoomOptions(
          adaptiveStream: true,
          dynacast: true,
          defaultAudioPublishOptions: AudioPublishOptions(
            dtx: true,
          ),
          defaultCameraCaptureOptions: CameraCaptureOptions(
            cameraPosition: CameraPosition.front,
            params: VideoParametersPresets.h720_169,
          ),
        ),
      );

      final listener = room.createListener();
      _listener = listener;
      _attachRoomListeners(listener);

      await room.connect(ticket.serverUrl, ticket.token);
      if (_disposed) {
        await listener.dispose();
        await room.disconnect();
        await room.dispose();
        return;
      }
      _room = room;

      try {
        await room.startAudio();
      } catch (_) {
        // Browser autoplay policies may block startAudio until a user gesture;
        // surface via canPlaybackAudio without failing the call.
      }
      _canPlaybackAudio = room.canPlaybackAudio;

      await room.localParticipant?.setMicrophoneEnabled(_micEnabled);
      if (_cameraEnabled) {
        try {
          await room.localParticipant?.setCameraEnabled(true);
        } catch (cameraError) {
          // Allow joining audio-only if camera permission/device is unavailable.
          _cameraEnabled = false;
          _error = 'Camera unavailable: $cameraError';
        }
      }
    } catch (error) {
      _error = '$error';
      await _cleanupRoom();
    } finally {
      _connecting = false;
      _safeNotify();
    }
  }

  void _attachRoomListeners(EventsListener<RoomEvent> listener) {
    listener
      ..on<RoomDisconnectedEvent>((_) {
        _reconnecting = false;
        _safeNotify();
      })
      ..on<RoomReconnectingEvent>((_) {
        _reconnecting = true;
        _safeNotify();
      })
      ..on<RoomReconnectedEvent>((_) {
        _reconnecting = false;
        _safeNotify();
      })
      ..on<AudioPlaybackStatusChanged>((event) {
        handleAudioPlaybackStatusChanged(event.isPlaying);
      })
      ..on<DataReceivedEvent>((event) {
        handleDataReceived(
          data: event.data,
          topic: event.topic,
          participantIdentity: event.participantIdentity,
        );
      })
      ..on<TranscriptionEvent>((event) {
        handleTranscription(event);
      })
      ..on<ParticipantConnectedEvent>((_) => _safeNotify())
      ..on<ParticipantDisconnectedEvent>((event) {
        if (isInoParticipant(event.participant)) {
          _inoState = null;
        }
        _safeNotify();
      })
      ..on<TrackPublishedEvent>((_) => _safeNotify())
      ..on<TrackUnpublishedEvent>((_) => _safeNotify())
      ..on<TrackSubscribedEvent>((_) => _safeNotify())
      ..on<TrackUnsubscribedEvent>((_) => _safeNotify())
      ..on<TrackMutedEvent>((_) => _safeNotify())
      ..on<TrackUnmutedEvent>((_) => _safeNotify())
      ..on<LocalTrackPublishedEvent>((_) => _safeNotify())
      ..on<LocalTrackUnpublishedEvent>((_) => _safeNotify())
      ..on<ActiveSpeakersChangedEvent>((event) {
        final inoSpeaking = event.speakers.any(isInoParticipant);
        if (inoSpeaking) {
          _inoState = 'speaking';
        } else if (_inoState == 'speaking') {
          _inoState = 'listening';
        }
        _safeNotify();
      });
  }

  /// Updates audio playback status from LiveKit's [AudioPlaybackStatusChanged] event.
  void handleAudioPlaybackStatusChanged(bool isPlaying) {
    if (_disposed) return;
    _canPlaybackAudio = isPlaying;
    _safeNotify();
  }

  /// Unlocks browser audio playback on a user gesture.
  Future<void> enableAudioPlayback() async {
    if (_disposed) return;
    final room = _room;
    if (room == null) return;
    try {
      await room.startAudio();
      _canPlaybackAudio = room.canPlaybackAudio;
      _safeNotify();
    } catch (error) {
      _error = 'Audio playback error: $error';
      _safeNotify();
    }
  }

  /// Handles speaking state changes for a participant (including Ino).
  void handleSpeakingChanged(Participant participant, bool speaking) {
    if (_disposed) return;
    if (isInoParticipant(participant)) {
      if (speaking) {
        _inoState = 'speaking';
      } else if (_inoState == 'speaking') {
        _inoState = 'listening';
      }
    }
    _safeNotify();
  }

  /// Handles incoming LiveKit DataChannel messages (e.g. `ino.call.events`).
  void handleDataReceived({
    required List<int> data,
    String? topic,
    String? participantIdentity,
  }) {
    if (_disposed) return;
    if (topic != kInoCallEventsTopic) return;
    try {
      final decoded = jsonDecode(utf8.decode(data));
      if (decoded is! Map<String, dynamic>) return;
      final type = decoded['type'] as String?;
      switch (type) {
        case 'state':
          final state = decoded['state'] as String?;
          if (state == 'listening' || state == 'thinking' || state == 'speaking') {
            _inoState = state;
            _safeNotify();
          }
        case 'transcript':
          final text = (decoded['text'] as String?)?.trim() ?? '';
          if (text.isEmpty) return;
          final speaker = (decoded['speaker'] as String?)?.trim();
          final turnId = (decoded['turnId'] as String?)?.trim();
          final isFinal = decoded['isFinal'] as bool? ?? true;
          _upsertCaption(
            CallCaptionEntry(
              turnId: (turnId != null && turnId.isNotEmpty)
                  ? turnId
                  : 'turn-${_captions.length + 1}',
              speaker: (speaker != null && speaker.isNotEmpty) ? speaker : 'Ino',
              text: text,
              isFinal: isFinal,
            ),
          );
          _safeNotify();
        case 'tool':
          final callId = (decoded['callId'] as String?)?.trim() ?? '';
          final name = (decoded['name'] as String?)?.trim() ?? '';
          final status = (decoded['status'] as String?)?.trim() ?? 'running';
          final label = (decoded['label'] as String?)?.trim();
          if (callId.isEmpty && name.isEmpty) return;
          _upsertTool(
            CallToolActivity(
              callId: callId.isNotEmpty ? callId : name,
              name: name,
              status: status,
              label: (label != null && label.isNotEmpty) ? label : name,
            ),
          );
          _safeNotify();
        case 'error':
          final message = (decoded['message'] as String?)?.trim();
          if (message != null && message.isNotEmpty) {
            _inoError = message;
            _safeNotify();
          }
      }
    } catch (_) {
      // Ignore malformed data payloads from unknown senders.
    }
  }

  /// Handles LiveKit [TranscriptionEvent] segments into the live caption list.
  void handleTranscription(TranscriptionEvent event) {
    if (_disposed || event.segments.isEmpty) return;
    final p = event.participant;
    final speaker = isInoParticipant(p)
        ? 'Ino'
        : (p is LocalParticipant
            ? 'You'
            : (p.name.isNotEmpty ? p.name : p.identity));
    var changed = false;
    for (final seg in event.segments) {
      final text = seg.text.trim();
      if (text.isEmpty) continue;
      _upsertCaption(
        CallCaptionEntry(
          turnId: seg.id.isNotEmpty ? seg.id : 'seg-${_captions.length + 1}',
          speaker: speaker,
          text: text,
          isFinal: seg.isFinal,
        ),
      );
      changed = true;
    }
    if (changed) {
      _safeNotify();
    }
  }

  void _upsertCaption(CallCaptionEntry entry) {
    final idx = _captions.indexWhere((c) => c.turnId == entry.turnId);
    if (idx >= 0) {
      _captions[idx] = entry;
    } else {
      _captions.add(entry);
      if (_captions.length > 50) {
        _captions.removeAt(0);
      }
    }
  }

  void _upsertTool(CallToolActivity activity) {
    final idx = _activeTools.indexWhere((t) => t.callId == activity.callId);
    if (idx >= 0) {
      _activeTools[idx] = activity;
    } else {
      _activeTools.add(activity);
      if (_activeTools.length > 12) {
        _activeTools.removeAt(0);
      }
    }
  }

  /// Publishes a `push_to_ask` control payload on `ino.call.control`.
  Future<void> sendPushToAsk({bool active = true}) async {
    if (_disposed) return;
    _pushToAskActive = active;
    _safeNotify();
    await _publishControlPayload(<String, dynamic>{
      'type': 'push_to_ask',
      'active': active,
    });
  }

  /// Publishes an `interrupt` control payload on `ino.call.control`.
  Future<void> sendInterrupt() async {
    if (_disposed) return;
    await _publishControlPayload(const <String, dynamic>{
      'type': 'interrupt',
    });
  }

  Future<void> _publishControlPayload(Map<String, dynamic> payload) async {
    final bytes = utf8.encode(jsonEncode(payload));
    final publisher = dataPublisher;
    if (publisher != null) {
      await publisher(bytes, topic: kInoCallControlTopic, reliable: true);
      return;
    }
    final local = _room?.localParticipant;
    if (local == null) return;
    try {
      await local.publishData(
        bytes,
        reliable: true,
        topic: kInoCallControlTopic,
      );
    } catch (error) {
      _inoError = 'Control message failed: $error';
      _safeNotify();
    }
  }

  Future<void> toggleMic() async {
    if (_disposed) return;
    final local = _room?.localParticipant;
    if (local == null) return;
    final next = !_micEnabled;
    try {
      await local.setMicrophoneEnabled(next);
      _micEnabled = next;
      _safeNotify();
    } catch (error) {
      _error = 'Microphone error: $error';
      _safeNotify();
    }
  }

  Future<void> toggleCamera() async {
    if (_disposed) return;
    final local = _room?.localParticipant;
    if (local == null) return;
    final next = !_cameraEnabled;
    try {
      await local.setCameraEnabled(next);
      _cameraEnabled = next;
      _error = null;
      _safeNotify();
    } catch (error) {
      _error = 'Camera error: $error';
      _safeNotify();
    }
  }

  Future<void> switchCamera() async {
    if (_disposed) return;
    final local = _room?.localParticipant;
    if (local == null || !_cameraEnabled) return;

    final track = local.videoTrackPublications
        .where((pub) => pub.source == TrackSource.camera)
        .map((pub) => pub.track)
        .whereType<LocalVideoTrack>()
        .firstOrNull;
    if (track == null) return;

    final nextPosition = _cameraPosition == CameraPosition.front
        ? CameraPosition.back
        : CameraPosition.front;
    try {
      await track.setCameraPosition(nextPosition);
      _cameraPosition = nextPosition;
      _safeNotify();
    } catch (error) {
      _error = 'Unable to switch camera: $error';
      _safeNotify();
    }
  }

  Future<void> disconnect() async {
    final activeRoomId = _roomId;
    _roomId = null;
    await _cleanupRoom();
    if (activeRoomId != null && activeRoomId.isNotEmpty) {
      try {
        await api.leaveCall(roomId: activeRoomId);
      } catch (_) {
        // Best-effort server cleanup on hangup.
      }
    }
    _safeNotify();
  }

  Future<void> _cleanupRoom() async {
    await _listener?.dispose();
    _listener = null;
    final room = _room;
    _room = null;
    if (room != null) {
      await room.disconnect();
      await room.dispose();
    }
    _reconnecting = false;
  }

  @override
  void dispose() {
    if (_disposed) return;
    _disposed = true;
    unawaited(disconnect());
    super.dispose();
  }
}
