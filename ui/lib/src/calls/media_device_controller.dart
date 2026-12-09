import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:livekit_client/livekit_client.dart';

import 'media_device_preferences.dart';

/// Callback seam for switching the active microphone on a live [Room].
typedef RoomAudioInputSwitcher = Future<void> Function(
  Room room,
  MediaDevice device,
);

/// Live media device controller backed by `livekit_client` 2.15+ `Room` and `Hardware` APIs.
/// Properly switches active audio input, audio output, and video input devices on Desktop & Web.
class MediaDeviceController extends ChangeNotifier {
  MediaDeviceController({
    this.room,
    this.audioInputSwitcher,
    MediaDevicePreferencesStore? preferencesStore,
    bool listenDeviceChanges = true,
  }) : _preferencesStore =
           preferencesStore ?? createDefaultMediaDevicePreferencesStore() {
    if (listenDeviceChanges) {
      _deviceSub = Hardware.instance.onDeviceChange.stream.listen((_) {
        unawaited(refreshDevices());
      });
    }
  }

  Room? room;
  final RoomAudioInputSwitcher? audioInputSwitcher;
  final MediaDevicePreferencesStore _preferencesStore;
  StreamSubscription<List<MediaDevice>>? _deviceSub;
  MediaDevicePreferences _preferences = const MediaDevicePreferences();
  bool _preferencesLoaded = false;

  List<MediaDevice> _audioInputs = const [];
  List<MediaDevice> _audioOutputs = const [];
  List<MediaDevice> _videoInputs = const [];

  MediaDevice? _selectedAudioInput;
  MediaDevice? _selectedAudioOutput;
  MediaDevice? _selectedVideoInput;
  String? _lastError;

  List<MediaDevice> get audioInputs => _audioInputs;
  List<MediaDevice> get audioOutputs => _audioOutputs;
  List<MediaDevice> get videoInputs => _videoInputs;

  MediaDevice? get selectedAudioInput => _selectedAudioInput;
  MediaDevice? get selectedAudioOutput => _selectedAudioOutput;
  MediaDevice? get selectedVideoInput => _selectedVideoInput;
  String? get lastError => _lastError;

  void clearError() {
    if (_lastError == null) return;
    _lastError = null;
    notifyListeners();
  }

  /// On Web, Safari/iOS and Firefox (without `speaker-selection`) report an
  /// empty `audioOutputs` list; surface "System default" instead of an error.
  bool get supportsSpeakerSelection => !kIsWeb || _audioOutputs.isNotEmpty;

  void attachRoom(Room? nextRoom) {
    room = nextRoom;
  }

  Future<void> refreshDevices() async {
    try {
      if (!_preferencesLoaded) {
        _preferences = await _preferencesStore.load();
        _preferencesLoaded = true;
      }

      _audioInputs = await Hardware.instance.audioInputs();
      _audioOutputs = await Hardware.instance.audioOutputs();
      _videoInputs = await Hardware.instance.videoInputs();

      _selectedAudioInput = _resolveSelection(
        _audioInputs,
        _selectedAudioInput ?? Hardware.instance.selectedAudioInput,
        preferredId: _preferences.audioInputId,
      );
      _selectedAudioOutput = _resolveSelection(
        _audioOutputs,
        _selectedAudioOutput ?? Hardware.instance.selectedAudioOutput,
        preferredId: _preferences.audioOutputId,
      );
      _selectedVideoInput = _resolveSelection(
        _videoInputs,
        _selectedVideoInput ?? Hardware.instance.selectedVideoInput,
        preferredId: _preferences.videoInputId,
      );
      _lastError = null;
      notifyListeners();
    } catch (e) {
      _lastError = 'Device scan failed: $e';
      notifyListeners();
    }
  }

  /// Resolves the active device from [list], preferring:
  /// 1. The user's saved [preferredId] (when still connected),
  /// 2. The OS/machine default device (`deviceId == 'default'` or a `'Default...'` label),
  /// 3. The [current] hardware selection (when still connected),
  /// 4. The first enumerated device.
  static MediaDevice? resolvePreferredOrDefaultDevice(
    List<MediaDevice> list, {
    String? preferredId,
    MediaDevice? current,
  }) {
    if (list.isEmpty) return null;
    if (preferredId != null && preferredId.trim().isNotEmpty) {
      final preferred = list
          .where((d) => d.deviceId == preferredId)
          .firstOrNull;
      if (preferred != null) return preferred;
    }
    final byDefaultId = list
        .where((d) => d.deviceId.trim().toLowerCase() == 'default')
        .firstOrNull;
    if (byDefaultId != null) return byDefaultId;

    final byDefaultLabel = list
        .where((d) => d.label.trim().toLowerCase().startsWith('default'))
        .firstOrNull;
    if (byDefaultLabel != null) return byDefaultLabel;

    if (current != null) {
      final match = list
          .where((d) => d.deviceId == current.deviceId)
          .firstOrNull;
      if (match != null) return match;
    }
    return list.first;
  }

  MediaDevice? _resolveSelection(
    List<MediaDevice> list,
    MediaDevice? current, {
    String? preferredId,
  }) => resolvePreferredOrDefaultDevice(
    list,
    preferredId: preferredId,
    current: current,
  );

  Future<void> selectAudioInput(MediaDevice device) async {
    try {
      final activeRoom = room;
      if (activeRoom != null) {
        final switcher = audioInputSwitcher ?? _switchRoomAudioInput;
        await switcher(activeRoom, device);
      } else {
        await Hardware.instance.selectAudioInput(device);
      }
      _selectedAudioInput = device;
      _preferences = _preferences.copyWith(audioInputId: device.deviceId);
      unawaited(_preferencesStore.save(_preferences));
      _lastError = null;
    } catch (e) {
      _lastError = 'Could not switch microphone: $e';
    }
    notifyListeners();
  }

  /// Switches the active microphone on [activeRoom] and restarts/replaces the
  /// published [LocalAudioTrack] on desktop so WebRTC re-opens the newly selected
  /// WASAPI/CoreAudio capture device instead of reusing the prior track's options.
  static Future<void> _switchRoomAudioInput(
    Room activeRoom,
    MediaDevice device,
  ) async {
    await activeRoom.setAudioInputDevice(device);
    if (kIsWeb) {
      // On Web, Room.setAudioInputDevice already invokes track.setDeviceId(...).
      return;
    }

    final local = activeRoom.localParticipant;
    if (local == null) return;
    final pub = local.getTrackPublicationBySource(TrackSource.microphone);
    if (pub == null || pub.muted) return;

    final track = pub.track;
    final nextOptions = (track is LocalAudioTrack)
        ? track.currentOptions.copyWith(deviceId: device.deviceId)
        : AudioCaptureOptions(deviceId: device.deviceId);

    if (track is LocalAudioTrack) {
      try {
        await track.restartTrack(nextOptions);
        return;
      } catch (_) {
        // Fall back to unpublishing and republishing when in-place restart fails.
      }
    }

    await local.removePublishedTrack(pub.sid);
    await local.setMicrophoneEnabled(true, audioCaptureOptions: nextOptions);
  }

  Future<void> selectAudioOutput(MediaDevice device) async {
    try {
      final activeRoom = room;
      if (activeRoom != null) {
        await activeRoom.setAudioOutputDevice(device);
      } else {
        await Hardware.instance.selectAudioOutput(device);
      }
      _selectedAudioOutput = device;
      _preferences = _preferences.copyWith(audioOutputId: device.deviceId);
      unawaited(_preferencesStore.save(_preferences));
      _lastError = null;
    } catch (e) {
      _lastError = 'Could not switch speaker: $e';
    }
    notifyListeners();
  }

  Future<void> selectVideoInput(MediaDevice device) async {
    try {
      final activeRoom = room;
      if (activeRoom != null) {
        await activeRoom.setVideoInputDevice(device);
        final local = activeRoom.localParticipant;
        if (local != null && local.isCameraEnabled()) {
          await local.setCameraEnabled(false);
          await local.setCameraEnabled(
            true,
            cameraCaptureOptions: CameraCaptureOptions(
              deviceId: device.deviceId,
              params: VideoParametersPresets.h720_169,
            ),
          );
        }
      } else {
        Hardware.instance.selectedVideoInput = device;
      }
      _selectedVideoInput = device;
      _preferences = _preferences.copyWith(videoInputId: device.deviceId);
      unawaited(_preferencesStore.save(_preferences));
      _lastError = null;
    } catch (e) {
      _lastError = 'Could not switch camera: $e';
    }
    notifyListeners();
  }

  @override
  void dispose() {
    unawaited(_deviceSub?.cancel());
    super.dispose();
  }
}
