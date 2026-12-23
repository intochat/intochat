part of 'livekit_call_session.dart';

extension _LiveKitCallSessionEvents on LiveKitCallSession {
  void _onData(DataReceivedEvent event) {
    if (event.topic != _kInoEventsTopic) return;
    try {
      final map = jsonDecode(utf8.decode(event.data)) as Map<String, dynamic>;
      final type = map['type'] as String?;
      if (type == 'state') {
        _inoState = map['state'] as String?;
      } else if (type == 'tool') {
        final id = '${map['callId'] ?? ''}';
        final tool = CallToolActivity(
          callId: id,
          name: '${map['name'] ?? ''}',
          status: '${map['status'] ?? 'running'}',
          label: '${map['label'] ?? map['name'] ?? ''}',
        );
        final idx = _tools.indexWhere((t) => t.callId == id);
        if (idx >= 0) {
          _tools[idx] = tool;
        } else {
          _tools.add(tool);
        }
      } else if (type == 'error') {
        final msg = '${map['message'] ?? ''}';
        if (!isBenignInoError(msg)) {
          _emit(_state.value.copyWith(error: msg));
          return;
        }
      }
      _sync();
    } catch (_) {}
  }

  void _onTranscription(TranscriptionEvent event) {
    final speaker = event.participant.name.isNotEmpty
        ? event.participant.name
        : event.participant.identity;
    for (final seg in event.segments) {
      final text = seg.text.trim();
      if (text.isEmpty) continue;
      final idx = _captions.indexWhere((c) => c.turnId == seg.id);
      final entry = CallCaption(
        turnId: seg.id,
        speaker: speaker,
        text: text,
        isFinal: seg.isFinal,
      );
      if (idx >= 0) {
        _captions[idx] = entry;
      } else {
        _captions.add(entry);
        if (_captions.length > 50) _captions.removeAt(0);
      }
    }
    _sync();
  }

  CallParticipant _mapParticipant(Participant p, {required bool isLocal}) {
    VideoTrack? cam;
    VideoTrack? screen;
    for (final pub in p.videoTrackPublications) {
      final track = pub.track;
      if (pub.muted || track is! VideoTrack) continue;
      if (pub.source == TrackSource.screenShareVideo) {
        screen = track;
      } else {
        cam = track;
      }
    }
    return CallParticipant(
      id: p.identity,
      name: p.name.isNotEmpty ? p.name : p.identity,
      role: resolveParticipantRole(
        identity: p.identity,
        roleAttribute: p.attributes['intoChat.role'],
        isAgentKind: p.kind == ParticipantKind.AGENT,
      ),
      isLocal: isLocal,
      isMuted: !p.isMicrophoneEnabled(),
      isSpeaking: p.isSpeaking,
      videoTrack: cam,
      screenTrack: screen,
    );
  }

  CallAgentPhase _resolveAgentPhase(CallPhase phase) {
    if (phase == CallPhase.connecting) return CallAgentPhase.connecting;
    return switch (_inoState) {
      'speaking' => CallAgentPhase.speaking,
      'thinking' => CallAgentPhase.thinking,
      'listening' => CallAgentPhase.listening,
      _ => CallAgentPhase.waiting,
    };
  }
}
