import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:livekit_client/livekit_client.dart';

/// Live media device controller backed by official `livekit_client` `Hardware.instance` APIs.
/// Supports hot-switching microphone, speaker, and camera during an active call.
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

  List<MediaDevice> get audioInputs => _audioInputs;
  List<MediaDevice> get audioOutputs => _audioOutputs;
  List<MediaDevice> get videoInputs => _videoInputs;

  MediaDevice? get selectedAudioInput => _selectedAudioInput;
  MediaDevice? get selectedAudioOutput => _selectedAudioOutput;
  MediaDevice? get selectedVideoInput => _selectedVideoInput;

  void attachRoom(Room? nextRoom) {
    room = nextRoom;
  }

  Future<void> refreshDevices() async {
    try {
      _audioInputs = await Hardware.instance.audioInputs();
      _audioOutputs = await Hardware.instance.audioOutputs();
      _videoInputs = await Hardware.instance.videoInputs();

      _selectedAudioInput ??= _audioInputs.firstOrNull;
      _selectedAudioOutput ??= _audioOutputs.firstOrNull;
      _selectedVideoInput ??= _videoInputs.firstOrNull;
      notifyListeners();
    } catch (_) {
      // Device enumeration may be unavailable in headless test environments.
    }
  }

  Future<void> selectAudioInput(MediaDevice device) async {
    await Hardware.instance.selectAudioInput(device);
    _selectedAudioInput = device;
    notifyListeners();
  }

  Future<void> selectAudioOutput(MediaDevice device) async {
    await Hardware.instance.selectAudioOutput(device);
    _selectedAudioOutput = device;
    notifyListeners();
  }

  Future<void> selectVideoInput(MediaDevice device) async {
    final track = room?.localParticipant?.videoTrackPublications
        .firstOrNull?.track;
    if (track is LocalVideoTrack) {
      await track.switchCamera(device.deviceId, fastSwitch: true);
    }
    _selectedVideoInput = device;
    notifyListeners();
  }

  @override
  void dispose() {
    unawaited(_deviceSub?.cancel());
    super.dispose();
  }
}
