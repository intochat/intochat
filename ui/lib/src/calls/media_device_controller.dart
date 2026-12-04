import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:livekit_client/livekit_client.dart';

/// Live media device controller backed by `livekit_client` 2.15+ `Room` and `Hardware` APIs.
/// Properly switches active audio input, audio output, and video input devices on Desktop & Web.
class MediaDeviceController extends ChangeNotifier {
  MediaDeviceController({this.room}) {
    _deviceSub = Hardware.instance.onDeviceChange.stream.listen((_) {
      unawaited(refreshDevices());
    });
  }

  Room? room;
  StreamSubscription<List<MediaDevice>>? _deviceSub;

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

  void attachRoom(Room? nextRoom) {
    room = nextRoom;
  }

  Future<void> refreshDevices() async {
    try {
      _audioInputs = await Hardware.instance.audioInputs();
      _audioOutputs = await Hardware.instance.audioOutputs();
      _videoInputs = await Hardware.instance.videoInputs();

      _selectedAudioInput = _resolveSelection(_audioInputs, _selectedAudioInput ?? Hardware.instance.selectedAudioInput);
      _selectedAudioOutput = _resolveSelection(_audioOutputs, _selectedAudioOutput ?? Hardware.instance.selectedAudioOutput);
      _selectedVideoInput = _resolveSelection(_videoInputs, _selectedVideoInput ?? Hardware.instance.selectedVideoInput);
      _lastError = null;
      notifyListeners();
    } catch (e) {
      _lastError = 'Device scan failed: $e';
      notifyListeners();
    }
  }

  MediaDevice? _resolveSelection(List<MediaDevice> list, MediaDevice? current) {
    if (list.isEmpty) return null;
    if (current != null) {
      final match = list.where((d) => d.deviceId == current.deviceId).firstOrNull;
      if (match != null) return match;
    }
    return list.first;
  }

  Future<void> selectAudioInput(MediaDevice device) async {
    try {
      final activeRoom = room;
      if (activeRoom != null) {
        await activeRoom.setAudioInputDevice(device);
        // On Windows/Desktop, restart the published mic track with the new deviceId
        // so WebRTC re-opens the newly selected WASAPI capture device immediately.
        final local = activeRoom.localParticipant;
        if (local != null && local.isMicrophoneEnabled()) {
          await local.setMicrophoneEnabled(false);
          await local.setMicrophoneEnabled(
            true,
            audioCaptureOptions: AudioCaptureOptions(deviceId: device.deviceId),
          );
        }
      } else {
        await Hardware.instance.selectAudioInput(device);
      }
      _selectedAudioInput = device;
      _lastError = null;
    } catch (e) {
      _lastError = 'Could not switch microphone: $e';
    }
    notifyListeners();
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
