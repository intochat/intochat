import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:livekit_client/livekit_client.dart';
import 'package:shared_preferences/shared_preferences.dart';

final class MediaDevicesController extends ChangeNotifier {
  MediaDevicesController({bool listenChanges = true}) {
    if (listenChanges) {
      _sub = Hardware.instance.onDeviceChange.stream.listen((_) {
        unawaited(refresh());
      });
    }
  }

  static const _kMicKey = 'intochat.media.mic';
  static const _kSpeakerKey = 'intochat.media.speaker';
  static const _kCamKey = 'intochat.media.cam';

  StreamSubscription<List<MediaDevice>>? _sub;
  List<MediaDevice> _audioInputs = const [];
  List<MediaDevice> _audioOutputs = const [];
  List<MediaDevice> _videoInputs = const [];
  MediaDevice? _selectedMic;
  MediaDevice? _selectedSpeaker;
  MediaDevice? _selectedCam;

  List<MediaDevice> get audioInputs => _audioInputs;
  List<MediaDevice> get audioOutputs => _audioOutputs;
  List<MediaDevice> get videoInputs => _videoInputs;
  MediaDevice? get selectedMic => _selectedMic;
  MediaDevice? get selectedSpeaker => _selectedSpeaker;
  MediaDevice? get selectedCam => _selectedCam;

  Future<void> refresh() async {
    final prefs = await SharedPreferences.getInstance();
    _audioInputs = await Hardware.instance.audioInputs();
    _audioOutputs = await Hardware.instance.audioOutputs();
    _videoInputs = await Hardware.instance.videoInputs();
    _selectedMic = _pick(_audioInputs, prefs.getString(_kMicKey));
    _selectedSpeaker = _pick(_audioOutputs, prefs.getString(_kSpeakerKey));
    _selectedCam = _pick(_videoInputs, prefs.getString(_kCamKey));
    notifyListeners();
  }

  Future<void> selectMic(MediaDevice device) async {
    await Hardware.instance.selectAudioInput(device);
    _selectedMic = device;
    final prefs = await SharedPreferences.getInstance();
    await prefs.setString(_kMicKey, device.deviceId);
    notifyListeners();
  }

  Future<void> selectSpeaker(MediaDevice device) async {
    await Hardware.instance.selectAudioOutput(device);
    _selectedSpeaker = device;
    final prefs = await SharedPreferences.getInstance();
    await prefs.setString(_kSpeakerKey, device.deviceId);
    notifyListeners();
  }

  Future<void> selectCamera(MediaDevice device) async {
    _selectedCam = device;
    final prefs = await SharedPreferences.getInstance();
    await prefs.setString(_kCamKey, device.deviceId);
    notifyListeners();
  }

  MediaDevice? _pick(List<MediaDevice> list, String? id) {
    if (list.isEmpty) return null;
    if (id != null) {
      for (final d in list) {
        if (d.deviceId == id) return d;
      }
    }
    return list.first;
  }

  @override
  void dispose() {
    unawaited(_sub?.cancel());
    super.dispose();
  }
}
