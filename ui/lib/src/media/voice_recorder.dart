import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:path_provider/path_provider.dart';
import 'package:record/record.dart';

import 'voice_file_io.dart'
    if (dart.library.js_interop) 'voice_file_web.dart'
    as voice_file;

final class VoiceClip {
  const VoiceClip({
    required this.bytes,
    required this.fileName,
    required this.mimeType,
  });

  final Uint8List bytes;
  final String fileName;
  final String mimeType;
}

final class VoiceRecorder extends ChangeNotifier {
  VoiceRecorder([this._recorder]);

  AudioRecorder? _recorder;
  bool _recording = false;
  bool _busy = false;
  String? _path;
  Timer? _timer;
  int _seconds = 0;
  int _generation = 0;
  String? _lastError;

  bool get isRecording => _recording;
  bool get isBusy => _busy;
  int get elapsedSeconds => _seconds;
  String? get lastError => _lastError;

  AudioRecorder _ensureRecorder() => _recorder ??= AudioRecorder();

  Future<void> start() async {
    if (_recording || _busy) return;
    final generation = ++_generation;
    _busy = true;
    _lastError = null;
    notifyListeners();
    try {
      final recorder = _ensureRecorder();
      if (!await recorder.hasPermission()) {
        _lastError = 'Microphone permission denied.';
        return;
      }
      final path = kIsWeb
          ? ''
          : '${(await getTemporaryDirectory()).path}/intochat_voice_${DateTime.now().millisecondsSinceEpoch}.wav';
      await recorder.start(
        const RecordConfig(
          encoder: AudioEncoder.wav,
          sampleRate: 16000,
          numChannels: 1,
        ),
        path: path,
      );
      if (generation != _generation) return;
      _path = path.isEmpty ? null : path;
      _seconds = 0;
      _recording = true;
      _timer?.cancel();
      _timer = Timer.periodic(const Duration(seconds: 1), (_) {
        _seconds++;
        notifyListeners();
      });
    } catch (error) {
      _lastError = '$error';
    } finally {
      if (generation == _generation) {
        _busy = false;
        notifyListeners();
      }
    }
  }

  Future<VoiceClip?> stop() async {
    if (!_recording || _busy) return null;
    final generation = ++_generation;
    _busy = true;
    _timer?.cancel();
    notifyListeners();
    final recordedPath = _path;
    _path = null;
    try {
      final stoppedPath = await _recorder?.stop() ?? recordedPath;
      if (generation != _generation ||
          stoppedPath == null ||
          stoppedPath.isEmpty) {
        return null;
      }
      final bytes = Uint8List.fromList(
        await voice_file.readVoiceBytes(stoppedPath),
      );
      await voice_file.deleteVoiceFile(stoppedPath);
      if (bytes.isEmpty) return null;
      return VoiceClip(
        bytes: bytes,
        fileName: 'voice.wav',
        mimeType: 'audio/wav',
      );
    } catch (error) {
      _lastError = '$error';
      return null;
    } finally {
      if (generation == _generation) {
        _recording = false;
        _busy = false;
        notifyListeners();
      }
    }
  }

  Future<void> cancel() async {
    final generation = ++_generation;
    _timer?.cancel();
    final path = _path;
    _path = null;
    try {
      await _recorder?.cancel();
    } finally {
      if (path != null) {
        try {
          await voice_file.deleteVoiceFile(path);
        } catch (_) {}
      }
      if (generation == _generation) {
        _recording = false;
        _busy = false;
        notifyListeners();
      }
    }
  }

  @override
  void dispose() {
    _timer?.cancel();
    unawaited(_recorder?.dispose());
    super.dispose();
  }
}
