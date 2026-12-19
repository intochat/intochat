part of 'livekit_call_controller.dart';

extension LiveKitCallControllerRemoteControl on LiveKitCallController {
  Future<void> requestRemoteControl() async {
    final share = activeScreenShare;
    if (share == null || share.$1 is LocalParticipant) return;
    _remoteControlRequestedByMe = true;
    _safeNotify();
    await _publishJson(kRemoteControlTopic, {
      'type': 'control_request',
      'target': share.$1.identity,
    });
  }

  Future<void> approveRemoteControl() async {
    final requester = _remoteControlRequestFrom;
    if (requester == null) return;
    _remoteControlGrantedTo = requester;
    _remoteControlRequestFrom = null;
    _remoteControlRequestName = null;
    _safeNotify();
    await _publishJson(kRemoteControlTopic, {
      'type': 'control_grant',
      'target': requester,
    });
  }

  Future<void> denyRemoteControl() async {
    final requester = _remoteControlRequestFrom;
    _remoteControlRequestFrom = null;
    _remoteControlRequestName = null;
    _safeNotify();
    if (requester != null) {
      await _publishJson(kRemoteControlTopic, {
        'type': 'control_deny',
        'target': requester,
      });
    }
  }

  Future<void> revokeRemoteControl() async {
    final prevGranted = _remoteControlGrantedTo;
    final prevHost = _remoteControlHostIdentity;
    _remoteControlGrantedTo = null;
    _remoteControlHostIdentity = null;
    _remoteControlRequestedByMe = false;
    _pendingInoAction = null;
    _remoteControlRequestFrom = null;
    _remoteControlRequestName = null;
    _safeNotify();
    if (prevGranted != null || prevHost != null) {
      await _publishJson(kRemoteControlTopic, {
        'type': 'control_revoke',
        'target': prevGranted ?? prevHost,
      });
    }
  }

  void sendRemoteMouseMove(double nx, double ny) {
    if (!isRemoteControlling) return;
    final now = DateTime.now();
    if (now.difference(_lastRemoteMoveSentAt).inMilliseconds < 16) return;
    _lastRemoteMoveSentAt = now;
    unawaited(
      _publishJson(kRemoteControlTopic, {
        'type': 'mouse_move',
        'nx': nx,
        'ny': ny,
      }, reliable: false),
    );
  }

  void sendRemoteMouseButton(String button, bool down) {
    if (!isRemoteControlling) return;
    unawaited(
      _publishJson(kRemoteControlTopic, {
        'type': 'mouse_button',
        'button': button,
        'down': down,
      }, reliable: true),
    );
  }

  void sendRemoteMouseWheel(double dx, double dy) {
    if (!isRemoteControlling) return;
    unawaited(
      _publishJson(kRemoteControlTopic, {
        'type': 'mouse_wheel',
        'dx': dx,
        'dy': dy,
      }, reliable: false),
    );
  }

  void sendRemoteKeyEvent(int virtualKey, bool down) {
    if (!isRemoteControlling) return;
    unawaited(
      _publishJson(kRemoteControlTopic, {
        'type': 'key',
        'vk': virtualKey,
        'down': down,
      }, reliable: true),
    );
  }

  void _handleRemoteControlData(List<int> data, String? participantIdentity) {
    if (participantIdentity == null || participantIdentity.isEmpty) return;
    final localId = _room?.localParticipant?.identity;
    try {
      final decoded = jsonDecode(utf8.decode(data));
      if (decoded is! Map<String, dynamic>) return;
      final type = decoded['type'] as String?;
      final target = decoded['target'] as String?;
      switch (type) {
        case 'control_request':
          if (!_screenShareEnabled) return;
          if (target != null && target != localId) return;
          _remoteControlRequestFrom = participantIdentity;
          _remoteControlRequestName = _resolveCollabName(participantIdentity);
          _safeNotify();
        case 'control_grant':
          if (target != null && target != localId) return;
          _remoteControlHostIdentity = participantIdentity;
          _remoteControlRequestedByMe = false;
          _safeNotify();
        case 'control_deny':
          if (target != null && target != localId) return;
          _remoteControlRequestedByMe = false;
          _remoteControlHostIdentity = null;
          _safeNotify();
        case 'control_revoke':
          if (_remoteControlGrantedTo == participantIdentity) {
            _remoteControlGrantedTo = null;
          }
          if (_remoteControlHostIdentity == participantIdentity) {
            _remoteControlHostIdentity = null;
          }
          _remoteControlRequestedByMe = false;
          _safeNotify();
        case 'mouse_move':
          if (!_screenShareEnabled ||
              _remoteControlGrantedTo != participantIdentity) {
            return;
          }
          final nx = (decoded['nx'] as num?)?.toDouble();
          final ny = (decoded['ny'] as num?)?.toDouble();
          if (nx != null && ny != null) {
            RemoteControlInjector.moveMouseNormalized(nx, ny);
          }
        case 'mouse_button':
          if (!_screenShareEnabled ||
              _remoteControlGrantedTo != participantIdentity) {
            return;
          }
          final button = decoded['button'] as String?;
          final down = decoded['down'] as bool?;
          if (button != null && down != null) {
            RemoteControlInjector.mouseButton(button: button, down: down);
          }
        case 'mouse_wheel':
          if (!_screenShareEnabled ||
              _remoteControlGrantedTo != participantIdentity) {
            return;
          }
          final dx = (decoded['dx'] as num?)?.toDouble() ?? 0.0;
          final dy = (decoded['dy'] as num?)?.toDouble() ?? 0.0;
          RemoteControlInjector.mouseWheel(dx: dx, dy: dy);
        case 'key':
          if (!_screenShareEnabled ||
              _remoteControlGrantedTo != participantIdentity) {
            return;
          }
          final vk = (decoded['vk'] as num?)?.toInt();
          final down = decoded['down'] as bool?;
          if (vk != null && down != null) {
            RemoteControlInjector.keyEvent(virtualKey: vk, down: down);
          }
      }
    } catch (_) {}
  }
}
