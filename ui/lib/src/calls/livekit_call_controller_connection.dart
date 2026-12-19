part of 'livekit_call_controller.dart';

extension LiveKitCallControllerConnection on LiveKitCallController {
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
        _canPlaybackAudio = false;
      }

      if (initialDevices.audioOutput != null) {
        try {
          await room.setAudioOutputDevice(initialDevices.audioOutput!);
        } catch (_) {}
      }

      if (initialDevices.audioInput != null) {
        try {
          await room.setAudioInputDevice(initialDevices.audioInput!);
        } catch (_) {}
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
    } catch (_) {}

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
      } catch (_) {}
    }
    if (room != null) {
      try {
        room.unregisterTextStreamHandler(kLiveKitTranscriptionTopic);
      } catch (_) {}
      try {
        await room.disconnect();
      } on PlatformException catch (e) {
        if (e.code != 'dataChannelCloseFailed') {
          debugPrint(
            'LiveKit disconnect PlatformException: ${e.code} ${e.message}',
          );
        }
      } catch (_) {}
      try {
        await room.dispose();
      } on PlatformException catch (e) {
        if (e.code != 'dataChannelCloseFailed') {
          debugPrint(
            'LiveKit dispose PlatformException: ${e.code} ${e.message}',
          );
        }
      } catch (_) {}
    }
  }
}
