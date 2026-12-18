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

/// LiveKit data-channel topic for collaborative cursors & laser pings.
const String kCollabTopic = 'intochat.collab';

/// LiveKit data-channel topic for consent-gated remote control input.
const String kRemoteControlTopic = 'intochat.remote_control';

/// A remote participant's live cursor over the shared screen (normalized 0..1).
class CollabCursor {
  const CollabCursor({
    required this.identity,
    required this.displayName,
    required this.nx,
    required this.ny,
    required this.updatedAt,
  });

  final String identity;
  final String displayName;
  final double nx;
  final double ny;
  final DateTime updatedAt;
}

/// An ephemeral click/laser ping over the shared screen (normalized 0..1).
class CollabPing {
  const CollabPing({
    required this.identity,
    required this.displayName,
    required this.nx,
    required this.ny,
    required this.createdAt,
  });

  final String identity;
  final String displayName;
  final double nx;
  final double ny;
  final DateTime createdAt;
}

class InoActionProposal {
  const InoActionProposal({
    required this.actionId,
    required this.label,
    required this.nx,
    required this.ny,
  });

  final String actionId;
  final String label;
  final double nx;
  final double ny;
}

/// DataChannel topic used by the `ino-voice` worker for live events.
const String kInoCallEventsTopic = 'ino.call.events';

/// DataChannel topic used by the client to send control commands to `ino-voice`.
const String kInoCallControlTopic = 'ino.call.control';

/// LiveKit Agents 1.x text stream topic for live user and agent transcriptions.
const String kLiveKitTranscriptionTopic = 'lk.transcription';

/// Returns true when [participant] is the Ino voice agent participant.
bool isInoParticipant(Participant participant) =>
    roleOf(participant) == CallParticipantRole.assistant;

/// Returns true when [identity] identifies the Ino voice agent.
bool isInoIdentity(String identity) =>
    identity == 'agent-ino' || identity.startsWith('agent-');

/// Optional test seam for publishing DataChannel payloads without a live room.
typedef CallDataPublisher = Future<void> Function(
  List<int> data, {
  String? topic,
  bool? reliable,
});

/// Controller for peer and group audio/video calls over LiveKit.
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

  /// The brain that hosts the call room. The launch plan/ticket supplies it; it is not
  /// necessarily the brain that hosts the conversation (a friend may have created the DM).
  String? hostBrain;

  /// The brain that hosts the conversation the call belongs to.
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

  // Screen sharing, collaboration & remote control state.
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
  String?
  _remoteControlGrantedTo; // Sharer side: identity allowed to control us
  String?
  _remoteControlHostIdentity; // Viewer side: sharer who granted us control
  bool _remoteControlRequestedByMe = false;
  InoActionProposal? _pendingInoAction;

  InoActionProposal? get pendingInoAction => _pendingInoAction;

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

  /// Returns the currently active screen-share video track (local or remote), if any.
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

  /// Starts sharing an entire screen or specific window, with optional system audio & 60fps film mode.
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

  /// Stops local screen sharing and revokes any active remote control grant.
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

  /// Viewer: requests remote control from the active screen sharer.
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

  /// Sharer: approves the pending remote control request.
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

  /// Sharer: denies the pending remote control request.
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

  /// Sharer or Viewer: immediately revokes / releases remote control.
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
    } catch (_) {
      // Best-effort data channel send.
    }
  }

  // Ino live state, captions, tools & dispatch diagnostics.
  bool _includeIno = false;
  bool _agentDispatched = false;
  String? _agentDispatchError;
  String? _inoState;
  int _currentTurnEpoch = 0;
  int _interruptedEpoch = -1;
  bool _inoPlayoutBlockedByInterrupt = false;

  /// Current monotonic speaking turn epoch received on `ino.call.events`.
  int get currentTurnEpoch => _currentTurnEpoch;

  /// True while Ino's remote audio track is muted after an interrupt until a
  /// newer speaking turn (`turnEpoch > interruptedEpoch`) begins.
  bool get isInoPlayoutBlockedByInterrupt => _inoPlayoutBlockedByInterrupt;
  String? _inoError;
  // Null until the kernel says whether this room can answer; false hides Ask Ino instead of
  // offering a button that can never work (captions-only rooms, no voice model).
  bool? _answerCapable;
  bool _pushToAskActive = false;
  bool _canSummonIno = false;
  final List<CallCaptionEntry> _captions = <CallCaptionEntry>[];
  final List<CallToolActivity> _activeTools = <CallToolActivity>[];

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
    // A guest does not dispatch the agent itself; the call host does. Do not report
    // "unavailable" just because this client's join ticket says it did not dispatch.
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
    // Presence comes from what the server did with the assistant, not from this client's request
    // to include it: a joiner's ticket reports the host's dispatch, and a summoned assistant
    // announces itself with a state event before it publishes.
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

  /// Starts or joins a LiveKit peer/group call room, or redeems a shareable [inviteCode].
  Future<void> connect({
    String? roomId,
    String? inviteCode,
    bool includeIno = false,
    String? mode,
  }) async {
    if (_disposed || _connecting || isConnected) return;

    _connecting = true;
    _includeIno = includeIno;
    _answerCapable = null;
    _error = null;
    _inoError = null;
    _agentDispatched = false;
    _agentDispatchError = null;
    _cameraEnabled = initialVideoEnabled;
    _safeNotify();

    try {
      RoomJoinTicket ticket;
      if (inviteCode != null && inviteCode.trim().isNotEmpty) {
        ticket = await api.joinByInvite(
          inviteCode: inviteCode.trim(),
          displayName: displayName,
        );
        if (_disposed) return;
      } else {
        String resolvedRoomId;
        if (roomId != null && roomId.trim().isNotEmpty) {
          resolvedRoomId = roomId.trim();
        } else {
          final plan = await api.startCall(
            conversationId: conversationId,
            mode: mode,
            includeIno: includeIno,
            videoEnabled: initialVideoEnabled,
            hostBrain: hostBrain,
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
        ticket = await api.joinCall(
          roomId: resolvedRoomId,
          conversationId: conversationId,
          displayName: displayName,
          includeIno: includeIno,
          hostBrain: hostBrain,
          conversationHost: conversationHost,
        );
        if (_disposed) return;
      }

      handleJoinTicket(ticket);

      final initialDevices = await _resolveInitialMediaDevices();
      if (_disposed) return;

      final room = Room(
        roomOptions: RoomOptions(
          adaptiveStream: true,
          dynacast: true,
          defaultAudioCaptureOptions: AudioCaptureOptions(
            deviceId: initialDevices.audioInput?.deviceId,
          ),
          defaultAudioOutputOptions: AudioOutputOptions(
            deviceId: initialDevices.audioOutput?.deviceId,
          ),
          defaultAudioPublishOptions: const AudioPublishOptions(dtx: false),
          defaultCameraCaptureOptions: CameraCaptureOptions(
            deviceId: initialDevices.videoInput?.deviceId,
            cameraPosition: CameraPosition.front,
            params: VideoParametersPresets.h720_169,
          ),
        ),
      );

      final listener = room.createListener();
      _listener = listener;
      _attachRoomListeners(listener);
      room.registerTextStreamHandler(
        kLiveKitTranscriptionTopic,
        _handleTranscriptionTextStream,
      );

      await room.connect(ticket.serverUrl, ticket.token);
      if (_disposed) {
        await _teardownRoomResources(room: room, listener: listener);
        return;
      }
      _room = room;
      _connectedAt = DateTime.now();
      await seedTranscriptFromHistory();

      try {
        await room.startAudio();
        final webUnlocked = kIsWeb ? await unlockWebAudioPlayback() : true;
        _canPlaybackAudio = room.canPlaybackAudio || webUnlocked;
      } catch (_) {
        // Browser autoplay policies may block startAudio until a user gesture;
        // surface via canPlaybackAudio without failing the call.
        _canPlaybackAudio = false;
      }

      if (initialDevices.audioOutput != null) {
        try {
          await room.setAudioOutputDevice(initialDevices.audioOutput!);
        } catch (_) {
          // Best-effort applying preferred/default speaker.
        }
      }

      if (initialDevices.audioInput != null) {
        try {
          await room.setAudioInputDevice(initialDevices.audioInput!);
        } catch (_) {
          // Best-effort applying preferred/default microphone before publishing.
        }
      }

      await room.localParticipant?.setMicrophoneEnabled(
        _micEnabled,
        audioCaptureOptions: initialDevices.audioInput != null
            ? AudioCaptureOptions(deviceId: initialDevices.audioInput!.deviceId)
            : null,
      );
      if (_cameraEnabled) {
        try {
          await room.localParticipant?.setCameraEnabled(
            true,
            cameraCaptureOptions: initialDevices.videoInput != null
                ? CameraCaptureOptions(
                    deviceId: initialDevices.videoInput!.deviceId,
                    cameraPosition: CameraPosition.front,
                    params: VideoParametersPresets.h720_169,
                  )
                : null,
          );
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

  Future<
    ({
      MediaDevice? audioInput,
      MediaDevice? audioOutput,
      MediaDevice? videoInput,
    })
  >
  _resolveInitialMediaDevices() async {
    MediaDevicePreferences prefs = const MediaDevicePreferences();
    try {
      prefs = await _preferencesStore.load();
    } catch (_) {
      // Fall back to system default devices when preferences cannot be read.
    }

    List<MediaDevice> audioInputs = const [];
    List<MediaDevice> audioOutputs = const [];
    List<MediaDevice> videoInputs = const [];
    try {
      audioInputs = await Hardware.instance.audioInputs();
    } catch (_) {}
    try {
      audioOutputs = await Hardware.instance.audioOutputs();
    } catch (_) {}
    try {
      videoInputs = await Hardware.instance.videoInputs();
    } catch (_) {}

    return (
      audioInput: MediaDeviceController.resolvePreferredOrDefaultDevice(
        audioInputs,
        preferredId: prefs.audioInputId,
        current: Hardware.instance.selectedAudioInput,
      ),
      audioOutput: MediaDeviceController.resolvePreferredOrDefaultDevice(
        audioOutputs,
        preferredId: prefs.audioOutputId,
        current: Hardware.instance.selectedAudioOutput,
      ),
      videoInput: MediaDeviceController.resolvePreferredOrDefaultDevice(
        videoInputs,
        preferredId: prefs.videoInputId,
        current: Hardware.instance.selectedVideoInput,
      ),
    );
  }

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
      } catch (_) {
        // Best-effort ensure remote audio track is enabled on desktop/mobile.
      }
    }
  }

  /// Surfaces remote track subscription failures instead of silently dropping them.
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

  /// Updates audio playback status from LiveKit's [AudioPlaybackStatusChanged] event.
  void handleAudioPlaybackStatusChanged(bool isPlaying) {
    if (_disposed) return;
    _canPlaybackAudio = isPlaying;
    _safeNotify();
  }

  /// Records the server's LiveKit agent dispatch status from `/ai/calls/join`.
  void handleAgentDispatchResult({required bool dispatched, String? error}) {
    if (_disposed) return;
    _agentDispatched = dispatched;
    _agentDispatchError = error;
    _safeNotify();
  }

  /// Applies the server's `/ai/calls/join` ticket before the room connects: the brains the server
  /// resolved, the room the token belongs to, and whether the assistant was dispatched or is only
  /// summonable.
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

  /// Unlocks browser audio playback on a user gesture and retries subscribed remote audio tracks.
  @override
  Future<void> enableAudioPlayback() async {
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
              } catch (_) {
                // Individual track retry is best-effort.
              }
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

  /// Toggles remote audio playback mute across all subscribed remote audio tracks.
  @override
  Future<void> toggleSpeakerMute() async {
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
            } catch (_) {
              // Best-effort per-track mute toggle.
            }
          }
        }
      }
    }
    _safeNotify();
  }

  /// Handles speaking state changes for a participant (including Ino).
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

  /// Handles incoming LiveKit DataChannel messages (e.g. `ino.call.events`).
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
    } catch (_) {
      // Ignore malformed data payloads from unknown senders.
    }
  }

  /// Handles incoming LiveKit Agents 1.x `lk.transcription` text streams.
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
    // The kernel publishes every human's captions on its own behalf, so the speaker travels in
    // the attributes; fall back to the sender identity when a participant published its own.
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
      onError: (_) {
        // Ignore transient text stream read failures during reconnect/disconnect.
      },
      cancelOnError: true,
    );
  }

  /// Seeds the caption rail with the durable transcript so a late joiner or a reconnect sees the
  /// lines spoken before they arrived. Live lines then arrive on `lk.transcription`.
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
    } catch (_) {
      // History is best effort; live captions still arrive on lk.transcription.
    }
  }

  /// Upserts a LiveKit Agents 1.x `lk.transcription` text segment into live captions.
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

  /// Brings Ino into a room that was started without him (host only).
  @override
  Future<void> summonIno() async {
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

  /// Publishes a `push_to_ask` control payload on `ino.call.control`.
  @override
  Future<void> sendPushToAsk({bool active = true}) async {
    if (_disposed) return;
    _pushToAskActive = active;
    _safeNotify();
    await _publishControlPayload(<String, dynamic>{
      'type': 'push_to_ask',
      'active': active,
    });
  }

  /// Publishes an `interrupt` control payload on `ino.call.control` and keeps
  /// Ino's remote audio muted until a newer speaking `turnEpoch` arrives.
  @override
  Future<void> sendInterrupt() async {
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

  @override
  Future<void> toggleMic() async {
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

  @override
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

  @override
  void clearError() {
    if (_error == null) return;
    _error = null;
    _safeNotify();
  }

  @override
  Future<void> disconnect() async {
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
      } catch (_) {
        // Best-effort server cleanup on hangup.
      }
    }
    _safeNotify();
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

  Future<void> _cleanupRoom() async {
    _screenShareEnabled = false;
    _screenShareAudioEnabled = false;
    _screenShareMediaMode = false;
    _screenShareSourceName = null;
    _collaborationEnabled = false;
    _collabCursors.clear();
    _collabPings.clear();
    _remoteControlRequestFrom = null;
    _remoteControlRequestName = null;
    _remoteControlGrantedTo = null;
    _remoteControlHostIdentity = null;
    _remoteControlRequestedByMe = false;
    _pendingInoAction = null;
    final listener = _listener;
    _listener = null;
    final room = _room;
    _room = null;
    await _teardownRoomResources(room: room, listener: listener);
    _connectedAt = null;
    _localAudioLevel = 0.0;
    _remoteAudioLevel = 0.0;
    _reconnecting = false;
    _canSummonIno = false;
  }

  Future<void> _teardownRoomResources({
    Room? room,
    EventsListener<RoomEvent>? listener,
  }) async {
    if (listener != null) {
      try {
        await listener.dispose();
      } catch (_) {
        // Best-effort listener cleanup.
      }
    }
    if (room != null) {
      try {
        room.unregisterTextStreamHandler(kLiveKitTranscriptionTopic);
      } catch (_) {
        // Handler may not be registered or room already torn down.
      }
      try {
        await room.disconnect();
      } on PlatformException catch (e) {
        // flutter_webrtc on Windows can raise PlatformException(dataChannelCloseFailed)
        // when tearing down already-closed SCTP data channels.
        if (e.code != 'dataChannelCloseFailed') {
          debugPrint(
            'LiveKit disconnect PlatformException: ${e.code} ${e.message}',
          );
        }
      } catch (_) {
        // Best-effort disconnect on teardown.
      }
      try {
        await room.dispose();
      } on PlatformException catch (e) {
        if (e.code != 'dataChannelCloseFailed') {
          debugPrint(
            'LiveKit dispose PlatformException: ${e.code} ${e.message}',
          );
        }
      } catch (_) {
        // Best-effort dispose on teardown.
      }
    }
  }

  @override
  void dispose() {
    if (_disposed) return;
    _disposed = true;
    unawaited(disconnect());
    super.dispose();
  }
}
