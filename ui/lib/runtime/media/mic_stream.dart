import 'dart:async';
import 'dart:typed_data';

import 'package:record/record.dart';

abstract interface class MicStream {
  Future<List<String>> listInputDevices();
  Future<Stream<Uint8List>> start({String? deviceLabel});
  Future<void> stop();
}

final class RecordMicStream implements MicStream {
  RecordMicStream({AudioRecorder Function()? createRecorder})
    : _createRecorder = createRecorder ?? AudioRecorder.new;

  final AudioRecorder Function() _createRecorder;
  AudioRecorder? _recorder;
  bool _stopping = false;

  @override
  Future<List<String>> listInputDevices() async {
    final recorder = _recorder ??= _createRecorder();
    try {
      final devices = await recorder.listInputDevices();
      final labels = [
        for (final d in devices)
          if (d.label.trim().isNotEmpty) d.label.trim(),
      ];
      return labels.isEmpty ? const ['System Default'] : labels;
    } catch (_) {
      return const ['System Default'];
    }
  }

  @override
  Future<Stream<Uint8List>> start({String? deviceLabel}) async {
    await stop();
    final recorder = _recorder ??= _createRecorder();
    if (!await recorder.hasPermission()) {
      throw StateError('Microphone permission was denied.');
    }

    InputDevice? selected;
    if (deviceLabel != null &&
        deviceLabel.trim().isNotEmpty &&
        deviceLabel.trim().toLowerCase() != 'system default') {
      try {
        final devices = await recorder.listInputDevices();
        for (final d in devices) {
          if (d.label.trim().toLowerCase() ==
              deviceLabel.trim().toLowerCase()) {
            selected = d;
            break;
          }
        }
      } catch (_) {}
    }

    return recorder.startStream(
      RecordConfig(
        encoder: AudioEncoder.pcm16bits,
        sampleRate: 16000,
        numChannels: 1,
        echoCancel: true,
        noiseSuppress: true,
        device: selected,
      ),
    );
  }

  @override
  Future<void> stop() async {
    if (_stopping) return;
    _stopping = true;
    final recorder = _recorder;
    _recorder = null;
    if (recorder == null) {
      _stopping = false;
      return;
    }
    try {
      if (await recorder.isRecording()) {
        await recorder.stop();
      }
    } catch (_) {}
    try {
      await Future<void>.delayed(const Duration(milliseconds: 20));
      await recorder.dispose();
    } catch (_) {
    } finally {
      _stopping = false;
    }
  }
}
