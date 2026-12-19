part of 'livekit_call_controller.dart';

extension LiveKitCallControllerTranscription on LiveKitCallController {
  void _handleTranscriptionTextStream(
    TextStreamReader reader,
    String participantIdentity,
  ) {
    if (_disposed) return;
    final info = reader.info;
    final attributes = info?.attributes ?? const <String, String>{};
    final segmentId = (attributes['lk.segment_id']?.trim().isNotEmpty == true)
        ? attributes['lk.segment_id']!.trim()
        : (info?.id.isNotEmpty == true
              ? info!.id
              : 'stream-${_captions.length + 1}');
    final isAgentStream = isInoIdentity(participantIdentity);
    final attributeSpeaker = attributes['intoChat.speaker']?.trim();
    final speaker = (attributeSpeaker != null && attributeSpeaker.isNotEmpty)
        ? _resolveSpeakerLabel(attributeSpeaker)
        : _resolveSpeakerLabel(participantIdentity);
    final buffer = StringBuffer();

    reader.listen(
      (chunk) {
        if (_disposed || chunk.content.isEmpty) return;
        final String decoded;
        try {
          decoded = utf8.decode(chunk.content);
        } catch (_) {
          return;
        }
        if (decoded.isEmpty) return;
        if (isAgentStream) {
          buffer.write(decoded);
        } else {
          buffer
            ..clear()
            ..write(decoded);
        }
        final attrFinal = reader.info?.attributes['lk.transcription_final']
            ?.toLowerCase();
        final isFinal = attrFinal == 'true';
        handleTranscriptionTextChunk(
          segmentId: segmentId,
          participantIdentity: participantIdentity,
          speaker: speaker,
          text: buffer.toString(),
          isFinal: isFinal,
        );
      },
      onDone: () {
        if (_disposed) return;
        final finalText = buffer.toString().trim();
        if (finalText.isEmpty) return;
        final attrFinal = reader.info?.attributes['lk.transcription_final']
            ?.toLowerCase();
        final isFinal = attrFinal == null ? true : attrFinal == 'true';
        handleTranscriptionTextChunk(
          segmentId: segmentId,
          participantIdentity: participantIdentity,
          speaker: speaker,
          text: finalText,
          isFinal: isFinal,
        );
      },
      onError: (_) {},
      cancelOnError: true,
    );
  }

  Future<void> seedTranscriptFromHistory() async {
    final roomId = _roomId;
    if (roomId == null || roomId.isEmpty || _captions.isNotEmpty) return;
    try {
      final lines = await api.fetchCallTranscript(
        roomId: roomId,
        hostBrain: hostBrain,
      );
      if (_disposed || lines.isEmpty || _captions.isNotEmpty) return;
      final recent = lines.length > 50
          ? lines.sublist(lines.length - 50)
          : lines;
      for (final line in recent) {
        final text = line.text.trim();
        if (text.isEmpty) continue;
        final turnId = line.turnId?.trim() ?? '';
        _upsertCaption(
          CallCaptionEntry(
            turnId: turnId.isNotEmpty
                ? turnId
                : 'history-${_captions.length + 1}',
            speaker: line.speaker,
            text: text,
            isFinal: line.isFinal,
          ),
        );
      }
      _safeNotify();
    } catch (_) {}
  }

  void handleTranscriptionTextChunk({
    required String segmentId,
    required String participantIdentity,
    required String text,
    required bool isFinal,
    String? speaker,
  }) {
    if (_disposed) return;
    final trimmed = text.trim();
    if (trimmed.isEmpty) return;
    final resolvedSpeaker = (speaker != null && speaker.trim().isNotEmpty)
        ? speaker.trim()
        : _resolveSpeakerLabel(participantIdentity);
    _upsertCaption(
      CallCaptionEntry(
        turnId: segmentId.trim().isNotEmpty
            ? segmentId.trim()
            : 'seg-${_captions.length + 1}',
        speaker: resolvedSpeaker,
        text: trimmed,
        isFinal: isFinal,
      ),
    );
    _safeNotify();
  }

  String _resolveSpeakerLabel(String participantIdentity) {
    if (isInoIdentity(participantIdentity)) return 'Ino';
    final local = _room?.localParticipant;
    if (local != null && local.identity == participantIdentity) return 'You';
    final remote = _room?.remoteParticipants[participantIdentity];
    if (remote != null && remote.name.isNotEmpty) return remote.name;
    return participantIdentity.isNotEmpty ? participantIdentity : 'Participant';
  }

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

  void _markActiveInoCaptionInterrupted() {
    for (var i = _captions.length - 1; i >= 0; i--) {
      final entry = _captions[i];
      if (entry.speaker == 'Ino' && !entry.isFinal) {
        final nextText = entry.text.endsWith('—')
            ? entry.text
            : '${entry.text}—';
        _captions[i] = CallCaptionEntry(
          turnId: entry.turnId,
          speaker: entry.speaker,
          text: nextText,
          isFinal: true,
        );
        break;
      }
    }
  }

  Future<void> _setInoPlayoutEnabled(bool enabled) async {
    final ino = inoParticipant;
    if (ino == null) return;
    for (final pub in ino.audioTrackPublications) {
      final track = pub.track;
      if (track is RemoteAudioTrack) {
        try {
          if (enabled && !_speakerMuted) {
            await track.enable();
          } else {
            await track.disable();
          }
        } catch (_) {}
      }
    }
  }

  Future<void> _publishControlPayload(Map<String, dynamic> payload) =>
      _publishTopicPayload(kInoCallControlTopic, payload);

  Future<void> _publishTopicPayload(
    String topic,
    Map<String, dynamic> payload,
  ) async {
    final bytes = utf8.encode(jsonEncode(payload));
    final publisher = dataPublisher;
    if (publisher != null) {
      await publisher(bytes, topic: topic, reliable: true);
      return;
    }
    final local = _room?.localParticipant;
    if (local == null) return;
    try {
      await local.publishData(bytes, reliable: true, topic: topic);
    } catch (error) {
      if (topic == kInoCallControlTopic) {
        _inoError = 'Control message failed: $error';
        _safeNotify();
      }
    }
  }
}
