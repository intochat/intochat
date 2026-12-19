part of 'livekit_call_controller.dart';

extension LiveKitCallControllerEvents on LiveKitCallController {
  void _attachRoomListeners(EventsListener<RoomEvent> listener) {
    listener
      ..on<RoomDisconnectedEvent>((_) {
        _reconnecting = false;
        _connectedAt = null;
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
      ..on<TrackSubscriptionExceptionEvent>((event) {
        handleTrackSubscriptionException(event);
      })
      ..on<ParticipantConnectedEvent>((_) => _safeNotify())
      ..on<ParticipantDisconnectedEvent>((event) {
        if (isInoParticipant(event.participant)) {
          _inoState = null;
          _currentTurnEpoch = 0;
          _interruptedEpoch = -1;
          _inoPlayoutBlockedByInterrupt = false;
        }
        _safeNotify();
      })
      ..on<TrackPublishedEvent>((_) => _safeNotify())
      ..on<TrackUnpublishedEvent>((_) => _safeNotify())
      ..on<TrackSubscribedEvent>((event) {
        if (event.track is RemoteAudioTrack) {
          unawaited(
            _ensureRemoteAudioPlayback(event.track as RemoteAudioTrack),
          );
        }
        _safeNotify();
      })
      ..on<TrackUnsubscribedEvent>((_) => _safeNotify())
      ..on<TrackMutedEvent>((_) => _safeNotify())
      ..on<TrackUnmutedEvent>((_) => _safeNotify())
      ..on<LocalTrackPublishedEvent>((_) {
        _localTrackPublishRevision++;
        _safeNotify();
      })
      ..on<LocalTrackUnpublishedEvent>((_) => _safeNotify())
      ..on<ActiveSpeakersChangedEvent>((event) {
        var nextLocal = 0.0;
        var nextRemote = 0.0;
        for (final speaker in event.speakers) {
          final level = speaker.audioLevel.clamp(0.0, 1.0);
          if (speaker is LocalParticipant) {
            nextLocal = math.max(nextLocal, level);
          } else {
            nextRemote = math.max(nextRemote, level);
          }
        }
        _updateAudioLevels(
          local: _micEnabled ? nextLocal : 0.0,
          remote: _speakerMuted ? 0.0 : nextRemote,
          forceNotify: true,
        );
      });
  }

  void _updateAudioLevels({
    required double local,
    required double remote,
    bool forceNotify = false,
  }) {
    final now = DateTime.now();
    final changed =
        (local - _localAudioLevel).abs() > 0.03 ||
        (remote - _remoteAudioLevel).abs() > 0.03;
    _localAudioLevel = local.clamp(0.0, 1.0);
    _remoteAudioLevel = remote.clamp(0.0, 1.0);
    if (forceNotify ||
        (changed && now.difference(_lastLevelNotifyAt).inMilliseconds >= 80)) {
      _lastLevelNotifyAt = now;
      _safeNotify();
    }
  }

  Future<void> _ensureRemoteAudioPlayback(RemoteAudioTrack track) async {
    if (_disposed) return;
    final room = _room;
    if (room == null) return;
    if (_speakerMuted) {
      try {
        await track.disable();
      } catch (_) {}
      return;
    }
    if (kIsWeb) {
      try {
        await room.startAudio();
        final webUnlocked = await unlockWebAudioPlayback();
        _canPlaybackAudio = room.canPlaybackAudio || webUnlocked;
      } catch (_) {
        _canPlaybackAudio = false;
      }
      _safeNotify();
    } else if (!track.isActive) {
      try {
        await track.start();
      } catch (_) {}
    }
  }

  void handleTrackSubscriptionException(TrackSubscriptionExceptionEvent event) {
    if (_disposed) return;
    final participant = event.participant;
    final who = participant == null
        ? 'participant'
        : (isInoParticipant(participant)
              ? 'Ino'
              : (participant.name.isNotEmpty
                    ? participant.name
                    : participant.identity));
    final message =
        'Audio/video subscription failed for $who (${event.reason.name}).';
    if (participant != null && isInoParticipant(participant)) {
      _inoError = message;
    } else {
      _error = message;
    }
    _safeNotify();
  }

  void handleAudioPlaybackStatusChanged(bool isPlaying) {
    if (_disposed) return;
    _canPlaybackAudio = isPlaying;
    _safeNotify();
  }

  void handleAgentDispatchResult({required bool dispatched, String? error}) {
    if (_disposed) return;
    _agentDispatched = dispatched;
    _agentDispatchError = error;
    _safeNotify();
  }

  void handleJoinTicket(RoomJoinTicket ticket) {
    if (_disposed) return;
    hostBrain = ticket.hostBrain ?? hostBrain;
    conversationHost = ticket.conversationBrain ?? conversationHost;
    if (_roomId == null || _roomId!.isEmpty) {
      _roomId = ticket.roomName;
    }
    _canSummonIno = ticket.canSummonIno;
    handleAgentDispatchResult(
      dispatched: ticket.agentDispatched,
      error: ticket.agentDispatchError,
    );
  }

  void handleSpeakingChanged(Participant participant, bool speaking) {
    if (_disposed) return;
    if (isInoParticipant(participant)) {
      if (speaking) {
        if (_inoPlayoutBlockedByInterrupt) return;
        _inoState = 'speaking';
      } else if (_inoState == 'speaking') {
        _inoState = 'listening';
      }
    }
    _safeNotify();
  }

  void handleDataReceived({
    required List<int> data,
    String? topic,
    String? participantIdentity,
  }) {
    if (_disposed) return;
    if (topic == kCollabTopic) {
      _handleCollabData(data, participantIdentity);
      return;
    }
    if (topic == kRemoteControlTopic) {
      _handleRemoteControlData(data, participantIdentity);
      return;
    }
    if (topic != kInoCallEventsTopic) return;
    try {
      final decoded = jsonDecode(utf8.decode(data));
      if (decoded is! Map<String, dynamic>) return;
      final type = decoded['type'] as String?;
      switch (type) {
        case 'state':
          final state = decoded['state'] as String?;
          final rawEpoch = decoded['turnEpoch'];
          final epoch = rawEpoch is num ? rawEpoch.toInt() : null;
          if (state == 'listening' ||
              state == 'thinking' ||
              state == 'speaking') {
            if (state == 'speaking') {
              if (epoch != null) {
                if (epoch <= _interruptedEpoch) {
                  return;
                }
                _currentTurnEpoch = epoch;
              } else {
                _currentTurnEpoch++;
              }
              _inoPlayoutBlockedByInterrupt = false;
              _inoState = state;
              if (!_speakerMuted) {
                unawaited(_setInoPlayoutEnabled(true));
              }
            } else {
              _inoState = state;
            }
            _safeNotify();
          }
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
        case 'capabilities':
          final answer = decoded['answer'] as bool?;
          if (answer != null) {
            _answerCapable = answer;
            _safeNotify();
          }
        case 'error':
          final message = (decoded['message'] as String?)?.trim();
          if (message != null &&
              message.isNotEmpty &&
              !isBenignInoError(message)) {
            _inoError = message;
            _safeNotify();
          }
      }
    } catch (_) {}
  }
}
