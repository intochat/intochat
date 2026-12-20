part of 'talk_call_session_controller.dart';

extension _TalkCallSessionControllerEvents on TalkCallSessionController {
  void _onMicFrame(Uint8List pcm16) {
    if (_disposed || _tornDown) return;
    if (_micEnabled) {
      _socket?.send(pcm16);
    }
    final rms = _micEnabled ? _pcm16Rms(pcm16) : 0.0;
    final smoothed = (_localAudioLevel * 0.55 + rms * 0.45).clamp(0.0, 1.0);
    if ((smoothed - _localAudioLevel).abs() > 0.02) {
      _localAudioLevel = smoothed;
      _safeNotify();
    }
  }

  void _onAudio(Uint8List pcm16) {
    if (_disposed || _tornDown) return;
    if (isAudioGated) return;
    if (!_speakerMuted) {
      out.push(pcm16);
    }
    final rms = _speakerMuted ? 0.0 : _pcm16Rms(pcm16);
    final smoothed = (_remoteAudioLevel * 0.55 + rms * 0.45).clamp(0.0, 1.0);
    if ((smoothed - _remoteAudioLevel).abs() > 0.02) {
      _remoteAudioLevel = smoothed;
      _safeNotify();
    }
  }

  void _onEvent(TalkEvent event) {
    if (_disposed || _tornDown) return;
    switch (event) {
      case TalkStateEvent(:final state):
        if (state == TalkPhase.speaking) {
          _turnEpoch++;
        }
        _phase = state;
        if (state != TalkPhase.speaking) {
          _remoteAudioLevel = 0.0;
        }
        if (state == TalkPhase.listening) {
          _finalizeActiveReplyCaption(interrupted: false);
        }
        _safeNotify();
      case TalkHeardEvent(:final text):
        final trimmed = text.trim();
        _finalizeActiveReplyCaption(interrupted: false);
        _replyBuffer = '';
        _activeReplyTurnId = null;
        _activeTools.clear();
        if (trimmed.isNotEmpty) {
          _upsertCaption(
            CallCaptionEntry(
              turnId: 'talk-you-${++_turnSeq}',
              speaker: 'You',
              text: trimmed,
              isFinal: true,
            ),
          );
        }
        _safeNotify();
      case TalkReplyEvent(:final text):
        _replyBuffer = '$_replyBuffer$text';
        final trimmed = _replyBuffer.trim();
        if (trimmed.isNotEmpty) {
          _activeReplyTurnId ??= 'talk-ino-${++_turnSeq}';
          _upsertCaption(
            CallCaptionEntry(
              turnId: _activeReplyTurnId!,
              speaker: callTitle,
              text: trimmed,
              isFinal: false,
            ),
          );
          _safeNotify();
        }
      case TalkToolEvent():
        _upsertTool(
          CallToolActivity(
            callId: event.callId.isNotEmpty ? event.callId : event.name,
            name: event.name,
            status: event.status.name,
            label: event.displayLabel,
          ),
        );
        _safeNotify();
      case TalkCancelEvent():
        _interruptedEpoch = _turnEpoch;
        out.flush();
        _phase = TalkPhase.listening;
        _remoteAudioLevel = 0.0;
        _finalizeActiveReplyCaption(interrupted: true);
        _activeTools.removeWhere((t) => t.status == 'running');
        _safeNotify();
      case TalkErrorEvent(:final message):
        out.flush();
        final lower = message.toLowerCase();
        if (lower.contains('stopped by caller') ||
            lower.contains('cancelled by caller') ||
            lower.contains('canceled by caller')) {
          _remoteAudioLevel = 0.0;
          _safeNotify();
          return;
        }
        _error = message;
        _remoteAudioLevel = 0.0;
        _safeNotify();
    }
  }

  void _onError(Object error) {
    if (_disposed || _tornDown) return;
    final msg = '$error';
    if (msg.toLowerCase().contains('stopped by caller')) {
      return;
    }
    out.flush();
    _error = msg;
    _safeNotify();
  }

  void _upsertCaption(CallCaptionEntry entry) {
    final idx = _captions.indexWhere((c) => c.turnId == entry.turnId);
    if (idx >= 0) {
      _captions[idx] = entry;
    } else {
      _captions.add(entry);
      if (_captions.length > TalkCallSessionController._maxCaptions) {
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
      if (_activeTools.length > TalkCallSessionController._maxTools) {
        _activeTools.removeAt(0);
      }
    }
  }

  static double _pcm16Rms(Uint8List bytes) {
    final samples = bytes.length ~/ 2;
    if (samples == 0) return 0.0;
    final view = ByteData.sublistView(bytes);
    var sumSquares = 0.0;
    for (var i = 0; i < samples; i++) {
      final sample = view.getInt16(i * 2, Endian.little) / 32768.0;
      sumSquares += sample * sample;
    }
    return math.sqrt(sumSquares / samples).clamp(0.0, 1.0);
  }

  void _finalizeActiveReplyCaption({required bool interrupted}) {
    final turnId = _activeReplyTurnId;
    if (turnId == null) return;
    final idx = _captions.indexWhere((c) => c.turnId == turnId);
    if (idx >= 0) {
      final existing = _captions[idx];
      if (!existing.isFinal) {
        final nextText = interrupted && !existing.text.endsWith('â€”')
            ? '${existing.text}â€”'
            : existing.text;
        _captions[idx] = CallCaptionEntry(
          turnId: existing.turnId,
          speaker: existing.speaker,
          text: nextText,
          isFinal: true,
        );
      }
    }
    _replyBuffer = '';
    _activeReplyTurnId = null;
  }

  Future<void> _teardown() async {
    if (_tornDown) return;
    _tornDown = true;
    _connected = false;
    _connectedAt = null;
    _localAudioLevel = 0.0;
    _remoteAudioLevel = 0.0;
    _turnEpoch = 0;
    _interruptedEpoch = -1;

    final micSub = _micSub;
    final eventsSub = _eventsSub;
    final audioSub = _audioSub;
    final socket = _socket;
    _micSub = null;
    _eventsSub = null;
    _audioSub = null;
    _socket = null;

    const teardownTimeout = Duration(milliseconds: 250);
    await Future.wait(<Future<void>>[
      if (micSub != null)
        micSub.cancel().timeout(teardownTimeout).catchError((Object _) {}),
      if (eventsSub != null)
        eventsSub.cancel().timeout(teardownTimeout).catchError((Object _) {}),
      if (audioSub != null)
        audioSub.cancel().timeout(teardownTimeout).catchError((Object _) {}),
      Future<void>.sync(mic.stop)
          .timeout(teardownTimeout)
          .catchError((Object _) {}),
      if (socket != null)
        socket.close().timeout(teardownTimeout).catchError((Object _) {}),
      Future<void>.sync(out.stop)
          .timeout(teardownTimeout)
          .catchError((Object _) {}),
    ]);
  }
}
