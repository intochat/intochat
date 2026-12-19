part of 'livekit_call_controller.dart';

extension LiveKitCallControllerMedia on LiveKitCallController {
  Future<void> _enableAudioPlaybackImpl() async {
    if (_disposed) return;
    final room = _room;
    try {
      final webUnlocked = kIsWeb ? await unlockWebAudioPlayback() : true;
      if (room != null) {
        await room.startAudio();
        for (final participant in room.remoteParticipants.values) {
          for (final pub in participant.audioTrackPublications) {
            final track = pub.track;
            if (track != null && !_speakerMuted) {
              try {
                await track.start();
              } catch (_) {}
            }
          }
        }
      }
      _canPlaybackAudio = (room?.canPlaybackAudio ?? false) || webUnlocked;
      _safeNotify();
    } catch (error) {
      _canPlaybackAudio = false;
      _error = 'Audio playback error: $error';
      _safeNotify();
    }
  }

  Future<void> _toggleSpeakerMuteImpl() async {
    if (_disposed) return;
    _speakerMuted = !_speakerMuted;
    if (_speakerMuted) {
      _remoteAudioLevel = 0.0;
    }
    final room = _room;
    if (room != null) {
      for (final participant in room.remoteParticipants.values) {
        for (final pub in participant.audioTrackPublications) {
          final track = pub.track;
          if (track != null) {
            try {
              if (_speakerMuted) {
                await track.disable();
              } else {
                await track.enable();
              }
            } catch (_) {}
          }
        }
      }
    }
    _safeNotify();
  }

  Future<void> _summonInoImpl() async {
    final roomId = _roomId;
    if (_disposed || roomId == null || roomId.isEmpty) return;
    try {
      final result = await api.summonIno(roomId: roomId, hostBrain: hostBrain);
      handleAgentDispatchResult(
        dispatched: result.dispatched,
        error: result.error,
      );
    } catch (error) {
      _inoError = 'Could not invite Ino: $error';
      _safeNotify();
    }
  }

  Future<void> _sendPushToAskImpl({bool active = true}) async {
    if (_disposed) return;
    _pushToAskActive = active;
    _safeNotify();
    await _publishControlPayload(<String, dynamic>{
      'type': 'push_to_ask',
      'active': active,
    });
  }

  Future<void> _sendInterruptImpl() async {
    if (_disposed) return;
    _interruptedEpoch = math.max(_interruptedEpoch, _currentTurnEpoch);
    _inoPlayoutBlockedByInterrupt = true;
    _inoState = 'listening';
    _remoteAudioLevel = 0.0;
    _markActiveInoCaptionInterrupted();
    _activeTools.removeWhere((t) => t.status == 'running');
    _safeNotify();
    unawaited(_setInoPlayoutEnabled(false));
    await _publishControlPayload(const <String, dynamic>{'type': 'interrupt'});
  }

  Future<void> _toggleMicImpl() async {
    if (_disposed) return;
    final local = _room?.localParticipant;
    if (local == null) return;
    final next = !_micEnabled;
    try {
      await local.setMicrophoneEnabled(next);
      _micEnabled = next;
      if (!_micEnabled) {
        _localAudioLevel = 0.0;
      }
      _safeNotify();
    } catch (error) {
      _error = 'Microphone error: $error';
      _safeNotify();
    }
  }

  Future<void> _toggleCameraImpl() async {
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

  Future<void> _disconnectImpl() async {
    final activeRoomId = _roomId;
    _roomId = null;
    await _cleanupRoom();
    if (activeRoomId != null && activeRoomId.isNotEmpty) {
      try {
        await api.leaveCall(
          roomId: activeRoomId,
          hostBrain: hostBrain,
          conversationHost: conversationHost,
          conversationId: conversationId,
        );
      } catch (_) {}
    }
    _safeNotify();
  }
}
