import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:livekit_client/livekit_client.dart';

import 'call_api.dart';

/// Controller for peer and group audio/video calls over LiveKit.
class LiveKitCallController extends ChangeNotifier {
  LiveKitCallController({
    required this.api,
    required this.conversationId,
    this.initialVideoEnabled = true,
    this.displayName,
  });

  final CallApi api;
  final String conversationId;
  final bool initialVideoEnabled;
  final String? displayName;

  Room? _room;
  EventsListener<RoomEvent>? _listener;
  String? _roomId;
  bool _connecting = false;
  bool _reconnecting = false;
  bool _micEnabled = true;
  bool _cameraEnabled = true;
  CameraPosition _cameraPosition = CameraPosition.front;
  String? _error;

  Room? get room => _room;
  String? get roomId => _roomId;
  bool get isConnecting => _connecting;
  bool get isReconnecting => _reconnecting;
  bool get isConnected => _room?.connectionState == ConnectionState.connected;
  bool get isMicEnabled => _micEnabled;
  bool get isCameraEnabled => _cameraEnabled;
  CameraPosition get cameraPosition => _cameraPosition;
  String? get error => _error;

  LocalParticipant? get localParticipant => _room?.localParticipant;

  List<RemoteParticipant> get remoteParticipants =>
      _room?.remoteParticipants.values.toList(growable: false) ?? const [];

  List<Participant> get allParticipants {
    final local = localParticipant;
    return [
      ?local,
      ...remoteParticipants,
    ];
  }

  /// Starts or joins a LiveKit peer/group call room.
  Future<void> connect({String? roomId, bool includeIno = false}) async {
    if (_connecting || isConnected) return;

    _connecting = true;
    _error = null;
    _cameraEnabled = initialVideoEnabled;
    notifyListeners();

    try {
      String resolvedRoomId;
      if (roomId != null && roomId.trim().isNotEmpty) {
        resolvedRoomId = roomId.trim();
      } else {
        final plan = await api.startCall(
          conversationId: conversationId,
          mode: 'peer',
          includeIno: includeIno,
          videoEnabled: initialVideoEnabled,
        );
        if (plan.roomId == null || plan.roomId!.isEmpty) {
          throw StateError(
            plan.unavailableReason ?? 'Server did not return a peer room ID.',
          );
        }
        resolvedRoomId = plan.roomId!;
      }

      _roomId = resolvedRoomId;
      final ticket = await api.joinCall(
        roomId: resolvedRoomId,
        conversationId: conversationId,
        displayName: displayName,
      );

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
      _room = room;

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
      notifyListeners();
    }
  }

  void _attachRoomListeners(EventsListener<RoomEvent> listener) {
    listener
      ..on<RoomDisconnectedEvent>((_) {
        _reconnecting = false;
        notifyListeners();
      })
      ..on<RoomReconnectingEvent>((_) {
        _reconnecting = true;
        notifyListeners();
      })
      ..on<RoomReconnectedEvent>((_) {
        _reconnecting = false;
        notifyListeners();
      })
      ..on<ParticipantConnectedEvent>((_) => notifyListeners())
      ..on<ParticipantDisconnectedEvent>((_) => notifyListeners())
      ..on<TrackPublishedEvent>((_) => notifyListeners())
      ..on<TrackUnpublishedEvent>((_) => notifyListeners())
      ..on<TrackSubscribedEvent>((_) => notifyListeners())
      ..on<TrackUnsubscribedEvent>((_) => notifyListeners())
      ..on<TrackMutedEvent>((_) => notifyListeners())
      ..on<TrackUnmutedEvent>((_) => notifyListeners())
      ..on<LocalTrackPublishedEvent>((_) => notifyListeners())
      ..on<LocalTrackUnpublishedEvent>((_) => notifyListeners())
      ..on<ActiveSpeakersChangedEvent>((_) => notifyListeners());
  }

  Future<void> toggleMic() async {
    final local = _room?.localParticipant;
    if (local == null) return;
    final next = !_micEnabled;
    try {
      await local.setMicrophoneEnabled(next);
      _micEnabled = next;
      notifyListeners();
    } catch (error) {
      _error = 'Microphone error: $error';
      notifyListeners();
    }
  }

  Future<void> toggleCamera() async {
    final local = _room?.localParticipant;
    if (local == null) return;
    final next = !_cameraEnabled;
    try {
      await local.setCameraEnabled(next);
      _cameraEnabled = next;
      _error = null;
      notifyListeners();
    } catch (error) {
      _error = 'Camera error: $error';
      notifyListeners();
    }
  }

  Future<void> switchCamera() async {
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
      notifyListeners();
    } catch (error) {
      _error = 'Unable to switch camera: $error';
      notifyListeners();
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
    notifyListeners();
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
    unawaited(disconnect());
    super.dispose();
  }
}
