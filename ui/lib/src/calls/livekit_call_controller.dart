import 'dart:async';
import 'dart:convert';
import 'dart:math' as math;

import 'package:flutter/foundation.dart';
import 'package:flutter/services.dart';
import 'package:livekit_client/livekit_client.dart';

import 'call_api.dart';
import 'call_session_controller.dart';
import 'domain/call_turn_model.dart';
import 'media_device_controller.dart';
import 'media_device_preferences.dart';
import 'remote_control_injector.dart';
import 'web_audio_unlock.dart';

export 'call_session_controller.dart';

part 'livekit_call_controller_models.dart';
part 'livekit_call_controller_screen_share.dart';
part 'livekit_call_controller_remote_control.dart';
part 'livekit_call_controller_connection.dart';
part 'livekit_call_controller_events.dart';
part 'livekit_call_controller_transcription.dart';
part 'livekit_call_controller_media.dart';

class LiveKitCallController extends ChangeNotifier
    implements CallSessionController {
  LiveKitCallController({
    required this.api,
    required this.conversationId,
    this.hostBrain,
    this.conversationHost,
    this.callTitle = 'Call',
    this.initialVideoEnabled = true,
    this.displayName,
    this.dataPublisher,
    MediaDevicePreferencesStore? preferencesStore,
  }) : _cameraEnabled = initialVideoEnabled,
       _preferencesStore =
           preferencesStore ?? createDefaultMediaDevicePreferencesStore();

  final CallApi api;
  @override
  final String conversationId;

  String? hostBrain;
  String? conversationHost;
  @override
  final String callTitle;
  final bool initialVideoEnabled;
  final String? displayName;
  final CallDataPublisher? dataPublisher;
  final MediaDevicePreferencesStore _preferencesStore;

  Room? _room;
  EventsListener<RoomEvent>? _listener;
  String? _roomId;
  DateTime? _connectedAt;
  bool _disposed = false;
  bool _connecting = false;
  bool _reconnecting = false;
  bool _micEnabled = true;
  bool _speakerMuted = false;
  bool _cameraEnabled;
  bool _canPlaybackAudio = true;
  double _localAudioLevel = 0.0;
  double _remoteAudioLevel = 0.0;
  int _localTrackPublishRevision = 0;
  DateTime _lastLevelNotifyAt = DateTime.fromMillisecondsSinceEpoch(0);
  CameraPosition _cameraPosition = CameraPosition.front;
  String? _error;

  bool _screenShareEnabled = false;
  bool _screenShareAudioEnabled = false;
  bool _screenShareMediaMode = false;
  String? _screenShareSourceName;
  bool _collaborationEnabled = false;
  final Map<String, CollabCursor> _collabCursors = <String, CollabCursor>{};
  final List<CollabPing> _collabPings = <CollabPing>[];
  DateTime _lastCursorBroadcastAt = DateTime.fromMillisecondsSinceEpoch(0);
  DateTime _lastRemoteMoveSentAt = DateTime.fromMillisecondsSinceEpoch(0);
  String? _remoteControlRequestFrom;
  String? _remoteControlRequestName;
  String? _remoteControlGrantedTo;
  String? _remoteControlHostIdentity;
  bool _remoteControlRequestedByMe = false;
  InoActionProposal? _pendingInoAction;

  bool _includeIno = false;
  bool _agentDispatched = false;
  String? _agentDispatchError;
  String? _inoState;
  int _currentTurnEpoch = 0;
  int _interruptedEpoch = -1;
  bool _inoPlayoutBlockedByInterrupt = false;
  String? _inoError;
  bool? _answerCapable;
  bool _pushToAskActive = false;
  bool _canSummonIno = false;
  final List<CallCaptionEntry> _captions = <CallCaptionEntry>[];
  final List<CallToolActivity> _activeTools = <CallToolActivity>[];

  InoActionProposal? get pendingInoAction => _pendingInoAction;
  bool get isScreenSharing => _screenShareEnabled;
  bool get isScreenShareAudioEnabled => _screenShareAudioEnabled;
  bool get isScreenShareMediaMode => _screenShareMediaMode;
  String? get screenShareSourceName => _screenShareSourceName;
  bool get isCollaborationEnabled => _collaborationEnabled;

  List<CollabCursor> get collabCursors {
    final cutoff = DateTime.now().subtract(const Duration(seconds: 4));
    _collabCursors.removeWhere((_, v) => v.updatedAt.isBefore(cutoff));
    return _collabCursors.values.toList(growable: false);
  }

  List<CollabPing> get collabPings {
    final cutoff = DateTime.now().subtract(const Duration(milliseconds: 2200));
    _collabPings.removeWhere((p) => p.createdAt.isBefore(cutoff));
    return List.unmodifiable(_collabPings);
  }

  String? get remoteControlRequestFrom => _remoteControlRequestFrom;
  String? get remoteControlRequestName => _remoteControlRequestName;
  String? get remoteControlGrantedTo => _remoteControlGrantedTo;
  String? get remoteControlHostIdentity => _remoteControlHostIdentity;
  bool get isRemoteControlRequestedByMe => _remoteControlRequestedByMe;
  bool get isRemoteControlling => _remoteControlHostIdentity != null;

  int get currentTurnEpoch => _currentTurnEpoch;
  bool get isInoPlayoutBlockedByInterrupt => _inoPlayoutBlockedByInterrupt;

  Room? get room => _room;
  @override
  Room? get liveKitRoom => _room;
  @override
  String? get roomId => _roomId;
  @override
  DateTime? get connectedAt => _connectedAt;
  @override
  Duration get elapsed => _connectedAt == null
      ? Duration.zero
      : DateTime.now().difference(_connectedAt!);
  @override
  bool get isDisposed => _disposed;
  @override
  bool get isConnecting => _connecting;
  @override
  bool get isReconnecting => _reconnecting;
  @override
  bool get isConnected => _room?.connectionState == ConnectionState.connected;
  @override
  bool get isMicEnabled => _micEnabled;
  @override
  bool get isSpeakerMuted => _speakerMuted;
  @override
  bool get isCameraEnabled => _cameraEnabled;
  @override
  bool get canPlaybackAudio => _canPlaybackAudio;
  @override
  double get localAudioLevel => _localAudioLevel;
  @override
  double get remoteAudioLevel => _remoteAudioLevel;
  @override
  int get localTrackPublishRevision => _localTrackPublishRevision;
  CameraPosition get cameraPosition => _cameraPosition;
  @override
  String? get error => _error;

  @override
  bool get includeIno => _includeIno;
  @override
  bool get agentDispatched => _agentDispatched;
  @override
  String? get agentDispatchError => _agentDispatchError;
  @override
  String? get inoState => _inoState;
  @override
  CallAgentPhase get inoPhase {
    if (_agentDispatchError != null && _agentDispatchError!.trim().isNotEmpty) {
      return CallAgentPhase.failed;
    }
    if (_connecting) return CallAgentPhase.connecting;
    switch (_inoState) {
      case 'speaking':
        return CallAgentPhase.speaking;
      case 'thinking':
        return CallAgentPhase.thinking;
      case 'listening':
        return CallAgentPhase.listening;
    }
    if (_inoError != null && _inoError!.trim().isNotEmpty) {
      return CallAgentPhase.failed;
    }
    if (isInoConnected) return CallAgentPhase.listening;
    return CallAgentPhase.waiting;
  }

  @override
  String? get inoError => _inoError;
  @override
  bool get pushToAskActive => _pushToAskActive;

  @override
  bool get canSummonIno =>
      _canSummonIno && (!_agentDispatched || _answerCapable == false);

  @override
  List<CallCaptionEntry> get captions => List.unmodifiable(_captions);
  @override
  List<CallToolActivity> get activeTools => List.unmodifiable(_activeTools);

  @override
  CallDeviceCapabilities get capabilities {
    final hasIno = _agentDispatched || isInoConnected || _inoState != null;
    final canAsk = hasIno && (_answerCapable ?? true);
    return CallDeviceCapabilities(
      canSelectMic: true,
      canSelectSpeaker: true,
      canSelectCamera: true,
      canToggleVideo: true,
      canInvite: true,
      canPushToAsk: canAsk,
      canInterrupt: canAsk,
      canAnswer: canAsk,
    );
  }

  @override
  LocalParticipant? get localParticipant => _room?.localParticipant;

  @override
  List<RemoteParticipant> get remoteParticipants =>
      _room?.remoteParticipants.values.toList(growable: false) ?? const [];

  RemoteParticipant? get inoParticipant {
    for (final p in remoteParticipants) {
      if (roleOf(p) == CallParticipantRole.assistant) return p;
    }
    return null;
  }

  @override
  bool get isInoConnected => inoParticipant != null;

  @override
  List<Participant> get allParticipants {
    final local = localParticipant;
    return [?local, ...remoteParticipants];
  }

  @override
  bool get hasAnyActiveVideo {
    if (_cameraEnabled) return true;
    for (final p in allParticipants) {
      for (final pub in p.videoTrackPublications) {
        if (pub.track is VideoTrack && !pub.muted) {
          return true;
        }
      }
    }
    return false;
  }

  @override
  CallSurfaceMode get preferredSurfaceMode => hasAnyActiveVideo
      ? CallSurfaceMode.videoStage
      : CallSurfaceMode.audioStage;

  void _safeNotify() {
    if (!_disposed) {
      notifyListeners();
    }
  }

  @override
  Future<void> enableAudioPlayback() => _enableAudioPlaybackImpl();

  @override
  Future<void> toggleSpeakerMute() => _toggleSpeakerMuteImpl();

  @override
  Future<void> summonIno() => _summonInoImpl();

  @override
  Future<void> sendPushToAsk({bool active = true}) =>
      _sendPushToAskImpl(active: active);

  @override
  Future<void> sendInterrupt() => _sendInterruptImpl();

  @override
  Future<void> toggleMic() => _toggleMicImpl();

  @override
  Future<void> toggleCamera() => _toggleCameraImpl();

  @override
  void clearError() {
    if (_error == null) return;
    _error = null;
    _safeNotify();
  }

  @override
  Future<void> disconnect() => _disconnectImpl();

  @override
  void dispose() {
    if (_disposed) return;
    _disposed = true;
    unawaited(disconnect());
    super.dispose();
  }
}
