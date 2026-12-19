part of 'livekit_call_controller.dart';

extension LiveKitCallControllerScreenShare on LiveKitCallController {
  Future<void> respondToInoAction(bool approved) async {
    final proposal = _pendingInoAction;
    if (proposal == null) return;
    _pendingInoAction = null;
    _safeNotify();
    await _publishJson(kCollabTopic, {
      'type': 'ino_action_decision',
      'actionId': proposal.actionId,
      'approved': approved,
    });
  }

  (Participant, VideoTrack)? get activeScreenShare {
    final local = _room?.localParticipant;
    if (local != null) {
      for (final pub in local.videoTrackPublications) {
        if (pub.source == TrackSource.screenShareVideo &&
            pub.track is VideoTrack &&
            !pub.muted) {
          return (local, pub.track as VideoTrack);
        }
      }
    }
    for (final remote in remoteParticipants) {
      for (final pub in remote.videoTrackPublications) {
        if (pub.source == TrackSource.screenShareVideo &&
            pub.track is VideoTrack &&
            !pub.muted) {
          return (remote, pub.track as VideoTrack);
        }
      }
    }
    return null;
  }

  Future<void> startScreenShare({
    String? sourceId,
    String? sourceName,
    bool captureAudio = true,
    bool mediaMode = false,
  }) async {
    final local = _room?.localParticipant;
    if (local == null) return;
    try {
      final options = ScreenShareCaptureOptions(
        sourceId: sourceId,
        captureScreenAudio: captureAudio,
        maxFrameRate: mediaMode ? 60.0 : 30.0,
        params: mediaMode
            ? const VideoParameters(
                dimensions: VideoDimensions(1920, 1080),
                encoding: VideoEncoding(
                  maxBitrate: 4500 * 1000,
                  maxFramerate: 60,
                ),
              )
            : VideoParametersPresets.screenShareH1080FPS30,
      );
      await local.setScreenShareEnabled(
        true,
        captureScreenAudio: captureAudio,
        screenShareCaptureOptions: options,
      );
      _screenShareEnabled = true;
      _screenShareAudioEnabled = captureAudio;
      _screenShareMediaMode = mediaMode;
      _screenShareSourceName = sourceName;
      _localTrackPublishRevision++;
      _error = null;
      _safeNotify();
    } catch (error) {
      _error = 'Screen share failed: $error';
      _safeNotify();
    }
  }

  Future<void> stopScreenShare() async {
    final local = _room?.localParticipant;
    if (_remoteControlGrantedTo != null) {
      await revokeRemoteControl();
    }
    if (local != null) {
      try {
        await local.setScreenShareEnabled(false);
      } catch (_) {}
    }
    _screenShareEnabled = false;
    _screenShareAudioEnabled = false;
    _screenShareMediaMode = false;
    _screenShareSourceName = null;
    _remoteControlRequestFrom = null;
    _remoteControlRequestName = null;
    _localTrackPublishRevision++;
    _safeNotify();
  }

  void toggleCollaboration() {
    _collaborationEnabled = !_collaborationEnabled;
    _safeNotify();
  }

  void sendCollabCursor(double nx, double ny) {
    if (!_collaborationEnabled) return;
    final now = DateTime.now();
    if (now.difference(_lastCursorBroadcastAt).inMilliseconds < 33) return;
    _lastCursorBroadcastAt = now;
    unawaited(
      _publishJson(kCollabTopic, {
        'type': 'cursor',
        'nx': nx,
        'ny': ny,
      }, reliable: false),
    );
  }

  void sendCollabPing(double nx, double ny) {
    if (!_collaborationEnabled) return;
    final localId = _room?.localParticipant?.identity ?? 'local';
    final localName = _room?.localParticipant?.name ?? displayName ?? 'You';
    _collabPings.add(
      CollabPing(
        identity: localId,
        displayName: localName,
        nx: nx,
        ny: ny,
        createdAt: DateTime.now(),
      ),
    );
    _safeNotify();
    unawaited(
      _publishJson(kCollabTopic, {
        'type': 'ping',
        'nx': nx,
        'ny': ny,
      }, reliable: true),
    );
  }

  Future<void> _publishJson(
    String topic,
    Map<String, dynamic> payload, {
    bool reliable = true,
  }) async {
    final local = _room?.localParticipant;
    if (local == null) return;
    try {
      final bytes = utf8.encode(jsonEncode(payload));
      await local.publishData(bytes, reliable: reliable, topic: topic);
    } catch (_) {}
  }

  String _resolveCollabName(String participantIdentity) {
    final remote = _room?.remoteParticipants[participantIdentity];
    if (remote != null && remote.name.isNotEmpty) return remote.name;
    return participantIdentity;
  }

  void _handleCollabData(List<int> data, String? participantIdentity) {
    if (participantIdentity == null || participantIdentity.isEmpty) return;
    try {
      final decoded = jsonDecode(utf8.decode(data));
      if (decoded is! Map<String, dynamic>) return;
      final type = decoded['type'] as String?;
      final nx = (decoded['nx'] as num?)?.toDouble();
      final ny = (decoded['ny'] as num?)?.toDouble();
      if (nx == null || ny == null) return;
      final name = _resolveCollabName(participantIdentity);
      if (type == 'cursor') {
        _collabCursors[participantIdentity] = CollabCursor(
          identity: participantIdentity,
          displayName: name,
          nx: nx.clamp(0.0, 1.0),
          ny: ny.clamp(0.0, 1.0),
          updatedAt: DateTime.now(),
        );
        _safeNotify();
      } else if (type == 'ping') {
        _collabPings.add(
          CollabPing(
            identity: participantIdentity,
            displayName: name,
            nx: nx.clamp(0.0, 1.0),
            ny: ny.clamp(0.0, 1.0),
            createdAt: DateTime.now(),
          ),
        );
        _safeNotify();
      } else if (type == 'ino_action_proposal') {
        final actionId = (decoded['actionId'] as String?)?.trim() ?? '';
        final label = (decoded['label'] as String?)?.trim() ?? 'Ino action';
        if (actionId.isNotEmpty) {
          _pendingInoAction = InoActionProposal(
            actionId: actionId,
            label: label,
            nx: nx.clamp(0.0, 1.0),
            ny: ny.clamp(0.0, 1.0),
          );
          _safeNotify();
        }
      }
    } catch (_) {}
  }
}
