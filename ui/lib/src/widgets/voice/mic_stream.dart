import 'dart:async';

import 'package:flutter/services.dart';
import 'package:record/record.dart';

import '../../core/host_environment.dart';

/// Live microphone PCM16 stream source for full-duplex voice mode.
abstract interface class MicStream {
  Future<Stream<Uint8List>> start();
  Future<void> stop();
}

/// Native GTK-free PipeWire / ALSA 16 kHz PCM16 microphone bridge over
/// `intochat.os/audio` & `intochat.os/audio_pcm` (#933).
final class SovereignPipeWireMicStream implements MicStream {
  SovereignPipeWireMicStream({
    MethodChannel? controlChannel,
    EventChannel? pcmChannel,
  }) : _control =
           controlChannel ??
           const MethodChannel('intochat.os/audio', JSONMethodCodec()),
       _pcm =
           pcmChannel ??
           const EventChannel('intochat.os/audio_pcm', JSONMethodCodec());

  final MethodChannel _control;
  final EventChannel _pcm;

  @override
  Future<Stream<Uint8List>> start() async {
    await _control.invokeMethod<Object?>('initializePipeWire');
    await _control.invokeMethod<Object?>('startMicStream', {
      'sampleRate': 16000,
      'channels': 1,
      'format': 'pcm16le',
    });
    return _pcm.receiveBroadcastStream().map((event) {
      if (event is Uint8List) return event;
      if (event is List<int>) return Uint8List.fromList(event);
      if (event is List) {
        return Uint8List.fromList(event.cast<int>());
      }
      return Uint8List(0);
    });
  }

  @override
  Future<void> stop() async {
    try {
      await _control.invokeMethod<Object?>('stopMicStream');
    } catch (_) {}
  }
}

/// Captures 16 kHz mono PCM16 LE frames using `package:record` with hardware
/// echo cancellation and noise suppression enabled (or [SovereignPipeWireMicStream]
/// on bare-metal Sovereign DRM where GTK plugins are absent).
final class RecordMicStream implements MicStream {
  RecordMicStream({
    AudioRecorder Function()? createRecorder,
    this.sovereignPipeWire,
  }) : _createRecorder = createRecorder ?? AudioRecorder.new;

  final AudioRecorder Function() _createRecorder;
  final SovereignPipeWireMicStream? sovereignPipeWire;
  AudioRecorder? _recorder;
  SovereignPipeWireMicStream? _activePipeWire;

  @override
  Future<Stream<Uint8List>> start() async {
    if (IntoChatOSHostEnv.isSovereignBareMetal()) {
      final pw = _activePipeWire ??=
          sovereignPipeWire ?? SovereignPipeWireMicStream();
      return pw.start();
    }
    final recorder = _recorder ??= _createRecorder();
    if (!await recorder.hasPermission()) {
      throw StateError('Microphone permission was denied.');
    }
    return recorder.startStream(
      const RecordConfig(
        encoder: AudioEncoder.pcm16bits,
        sampleRate: 16000,
        numChannels: 1,
        echoCancel: true,
        noiseSuppress: true,
      ),
    );
  }

  @override
  Future<void> stop() async {
    final pw = _activePipeWire;
    _activePipeWire = null;
    if (pw != null) {
      await pw.stop();
    }
    final recorder = _recorder;
    _recorder = null;
    if (recorder == null) return;
    try {
      await recorder.stop();
    } catch (_) {}
    try {
      await recorder.dispose();
    } catch (_) {}
  }
}
