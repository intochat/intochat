import 'dart:async';
import 'dart:convert';
import 'dart:math' as math;
import 'dart:typed_data';

import 'package:intochat_os_flutter_shell/runtime/media/audio_out.dart';
import 'package:intochat_os_flutter_shell/runtime/media/call_audio_device_sync.dart';
import 'package:intochat_os_flutter_shell/runtime/media/mic_stream.dart';
import 'package:intochat_os_flutter_shell/runtime/transport/kernel_client.dart';

/// Client-side hardware verifier for Voice Settings and chat voice dictation:
/// streams live PCM16 RMS microphone input levels, plays a short chime tone
/// on the selected speaker, and handles one-shot chat dictation.
final class VoiceHardwareTester {
  VoiceHardwareTester({
    required this.client,
    required this.mic,
    required AudioOut audioOut,
    Duration? levelThrottle,
  }) : _out = audioOut,
       _levelThrottle = levelThrottle ?? const Duration(milliseconds: 100);

  static const int _testToneSampleRate = 24000;
  static const int _maxDictationPcmBytes = 5 * 1024 * 1024;

  final KernelClient client;
  final MicStream mic;
  final AudioOut _out;
  final Duration _levelThrottle;

  StreamSubscription<Uint8List>? _micTestSub;
  StreamSubscription<Uint8List>? _dictationSub;
  final BytesBuilder _dictationPcm = BytesBuilder(copy: false);
  bool _micTestActive = false;
  bool _dictating = false;
  int _micTestGen = 0;
  DateTime _lastLevelEmit = DateTime.fromMillisecondsSinceEpoch(0);

  bool get isMicTestActive => _micTestActive;

  Future<void> toggleChatDictation({required String selectedMic}) async {
    if (!_dictating) {
      _dictating = true;
      _dictationPcm.clear();
      try {
        final stream = await mic.start(deviceLabel: selectedMic);
        _dictationSub = stream.listen((chunk) {
          if (_dictationPcm.length + chunk.length <= _maxDictationPcmBytes) {
            _dictationPcm.add(chunk);
          }
        });
      } catch (_) {
        _dictating = false;
      }
      return;
    }

    _dictating = false;
    await _dictationSub?.cancel();
    _dictationSub = null;
    await mic.stop();
    final pcm = _dictationPcm.takeBytes();
    if (pcm.length < 320) return;
    final wav = CallAudioDeviceSync.wrapPcm16Wav(pcm, 16000);
    try {
      final res = await client.postAudioWav(
        '/ai/transcribe',
        wav,
        timeout: const Duration(seconds: 25),
      );
      final text = (res['text'] ?? '').toString().trim();
      if (text.isNotEmpty) {
        await client.dispatchScreenAct(
          appId: 'ino',
          target: '.',
          signal: 'chat.screen.send',
          value: text,
        );
      }
    } catch (_) {}
  }

  Future<void> toggleMicTest({required String selectedMic}) async {
    if (_micTestActive) {
      await stopMicTest();
      return;
    }
    await startMicTest(selectedMic: selectedMic);
  }

  Future<void> startMicTest({required String selectedMic}) async {
    final gen = ++_micTestGen;
    await _micTestSub?.cancel();
    _micTestSub = null;
    await mic.stop();
    if (gen != _micTestGen) return;

    _micTestActive = true;
    await _emitMicLevel(
      active: true,
      level: 0.0,
      status: 'Listening on $selectedMic...',
    );

    try {
      final stream = await mic.start(deviceLabel: selectedMic);
      if (gen != _micTestGen) {
        await mic.stop();
        return;
      }
      _micTestSub = stream.listen(
        (Uint8List pcm) {
          if (gen != _micTestGen || !_micTestActive) return;
          final now = DateTime.now();
          if (now.difference(_lastLevelEmit) < _levelThrottle) return;
          _lastLevelEmit = now;
          final level = computePcm16Level(pcm);
          unawaited(
            _emitMicLevel(
              active: true,
              level: level,
              status: level > 0.06
                  ? 'Input detected on $selectedMic'
                  : 'Listening on $selectedMic...',
            ),
          );
        },
        onError: (_) {
          if (gen != _micTestGen) return;
          unawaited(
            stopMicTest(
              status:
                  'Microphone "$selectedMic" disconnected during check. Try System Default.',
            ),
          );
        },
        onDone: () {
          if (gen != _micTestGen) return;
          unawaited(stopMicTest(status: 'Microphone check stopped.'));
        },
      );
    } catch (_) {
      _micTestActive = false;
      await _emitMicLevel(
        active: false,
        level: 0.0,
        status:
            'Could not access microphone "$selectedMic". Check OS permissions.',
      );
    }
  }

  Future<void> stopMicTest({String? status}) async {
    _micTestGen++;
    final wasActive = _micTestActive;
    _micTestActive = false;
    await _micTestSub?.cancel();
    _micTestSub = null;
    if (wasActive) {
      await mic.stop();
    }
    if (wasActive || status != null) {
      await _emitMicLevel(active: false, level: 0.0, status: status ?? 'Idle');
    }
  }

  Future<void> playSpeakerTestTone({
    required String selectedSpeaker,
    required bool keepAudioOutRunning,
  }) async {
    try {
      final routeResult = await _out.selectOutputDevice(selectedSpeaker);
      if (!keepAudioOutRunning) {
        await _out.start(_testToneSampleRate, deviceLabel: selectedSpeaker);
      }
      final tone = synthesizeTestChime(_testToneSampleRate);
      _out.push(tone);
      final status = routeResult.applied
          ? 'Played test tone on $selectedSpeaker.'
          : routeResult.notice ??
                'Played test tone on System Default (OS restricted routing to "$selectedSpeaker").';
      await _emitSpeakerTestStatus(status);
    } catch (_) {
      await _emitSpeakerTestStatus(
        'Could not play test tone on "$selectedSpeaker".',
      );
    }
  }

  Future<void> _emitMicLevel({
    required bool active,
    required double level,
    required String status,
  }) async {
    try {
      await client.dispatchScreenAct(
        appId: 'settings',
        target: '.',
        signal: 'settings.voice.sync-mic-level',
        value: jsonEncode({
          'active': active,
          'level': double.parse(level.clamp(0.0, 1.0).toStringAsFixed(3)),
          'status': status,
        }),
      );
    } catch (_) {}
  }

  Future<void> _emitSpeakerTestStatus(String status) async {
    try {
      await client.dispatchScreenAct(
        appId: 'settings',
        target: '.',
        signal: 'settings.voice.sync-speaker-test',
        value: status,
      );
    } catch (_) {}
  }

  Future<void> dispose() async {
    await _dictationSub?.cancel();
    _dictationSub = null;
    await stopMicTest();
  }

  static double computePcm16Level(Uint8List pcm16) {
    final sampleCount = pcm16.length ~/ 2;
    if (sampleCount == 0) return 0.0;
    final bd = ByteData.sublistView(pcm16);
    var sumSquares = 0.0;
    for (var i = 0; i < sampleCount; i++) {
      final sample = bd.getInt16(i * 2, Endian.little) / 32768.0;
      sumSquares += sample * sample;
    }
    final rms = math.sqrt(sumSquares / sampleCount);
    return (rms * 3.0).clamp(0.0, 1.0);
  }

  static Uint8List synthesizeTestChime(int sampleRate) {
    final durationSamples = (sampleRate * 0.42).round();
    final half = durationSamples ~/ 2;
    final bytes = Uint8List(durationSamples * 2);
    final bd = ByteData.sublistView(bytes);
    for (var i = 0; i < durationSamples; i++) {
      final freq = i < half ? 440.0 : 523.25;
      final t = i / sampleRate;
      final env = i < 400
          ? i / 400.0
          : (i > durationSamples - 800 ? (durationSamples - i) / 800.0 : 1.0);
      final sample = (math.sin(2 * math.pi * freq * t) * 0.25 * env * 32767)
          .round()
          .clamp(-32768, 32767);
      bd.setInt16(i * 2, sample, Endian.little);
    }
    return bytes;
  }
}
