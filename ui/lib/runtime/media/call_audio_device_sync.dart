import 'dart:async';
import 'dart:convert';
import 'dart:typed_data';

import 'package:intochat_os_flutter_shell/runtime/media/livekit_call_bridge.dart';
import 'package:intochat_os_flutter_shell/runtime/media/mic_stream.dart';
import 'package:intochat_os_flutter_shell/runtime/transport/kernel_client.dart';

typedef AudioDeviceSnapshot = ({List<String> mics, List<String> speakers});

/// Handles OS audio device enumeration, debounced hot-swap watching,
/// screen synchronization (`calls` and `settings`), and serialized async
/// execution for device rebind operations.
final class CallAudioDeviceSync {
  CallAudioDeviceSync({
    required this.client,
    required this.mic,
    required this.liveKit,
    required this.onHotSwap,
    this.debounce = const Duration(milliseconds: 250),
  }) {
    _startWatch();
  }

  static const String defaultDeviceLabel = 'System Default';

  final KernelClient client;
  final MicStream mic;
  final LiveKitCallBridge liveKit;
  final Future<void> Function(AudioDeviceSnapshot devices) onHotSwap;
  final Duration debounce;

  StreamSubscription<void>? _deviceChangeSub;
  Timer? _debounceTimer;
  Future<void> _serialChain = Future<void>.value();
  bool _disposed = false;

  void _startWatch() {
    try {
      _deviceChangeSub = liveKit.onDeviceChange.listen((_) {
        if (_disposed) return;
        _debounceTimer?.cancel();
        _debounceTimer = Timer(debounce, () {
          unawaited(
            enqueueSerialized(() async {
              final devices = await enumerateDevices();
              await onHotSwap(devices);
            }),
          );
        });
      }, onError: (_) {});
    } catch (_) {}
  }

  Future<void> enqueueSerialized(Future<void> Function() task) {
    final next = _serialChain.then((_) async {
      if (!_disposed) await task();
    });
    _serialChain = next.catchError((Object _) {});
    return next;
  }

  Future<AudioDeviceSnapshot> enumerateDevices() async {
    List<String> rawMics = const [];
    List<String> rawSpeakers = const [];
    try {
      rawMics = await mic.listInputDevices();
    } catch (_) {}
    if (rawMics.isEmpty ||
        (rawMics.length == 1 &&
            rawMics.first.toLowerCase() == 'system default')) {
      try {
        final lkInputs = await liveKit.enumerateAudioInputs();
        if (lkInputs.length > rawMics.length) rawMics = lkInputs;
      } catch (_) {}
    }
    try {
      rawSpeakers = await liveKit.enumerateAudioOutputs();
    } catch (_) {}
    return (
      mics: normalizeDeviceList(rawMics),
      speakers: normalizeDeviceList(rawSpeakers),
    );
  }

  Future<void> dispatchToScreen({
    required String appId,
    required String signal,
    required AudioDeviceSnapshot devices,
    required String selectedMic,
    required String selectedSpeaker,
  }) async {
    try {
      await client.dispatchScreenAct(
        appId: appId,
        target: '.',
        signal: signal,
        value: jsonEncode({
          'mics': devices.mics,
          'speakers': devices.speakers,
          'selectedMic': selectedMic,
          'selectedSpeaker': selectedSpeaker,
        }),
      );
    } catch (_) {}
  }

  Future<void> syncBothScreens({
    required AudioDeviceSnapshot devices,
    required String selectedMic,
    required String selectedSpeaker,
    String? excludeApp,
  }) async {
    final futures = <Future<void>>[];
    if (excludeApp != 'calls') {
      futures.add(
        dispatchToScreen(
          appId: 'calls',
          signal: 'calls.screen.sync-devices',
          devices: devices,
          selectedMic: selectedMic,
          selectedSpeaker: selectedSpeaker,
        ),
      );
    }
    if (excludeApp != 'settings') {
      futures.add(
        dispatchToScreen(
          appId: 'settings',
          signal: 'settings.voice.sync-devices',
          devices: devices,
          selectedMic: selectedMic,
          selectedSpeaker: selectedSpeaker,
        ),
      );
    }
    if (futures.isNotEmpty) await Future.wait(futures);
  }

  Future<void> appendTranscript(String speaker, String text) async {
    try {
      await client.dispatchScreenAct(
        appId: 'calls',
        target: '.',
        signal: 'calls.screen.append-utterance',
        value: '$speaker|$text',
      );
    } catch (_) {}
  }

  Future<void> syncMediaState({
    String? phase,
    String? agentPhase,
    String? engine,
    String? error,
    String? notice,
    String? selectedMic,
    String? selectedSpeaker,
    List<String>? participants,
    String? quotaCode,
    String? fallback,
    double? utilizationRatio,
    String? resetAt,
    String? periodKey,
  }) async {
    try {
      await client.dispatchScreenAct(
        appId: 'calls',
        target: '.',
        signal: 'calls.screen.sync-media',
        value: jsonEncode({
          'phase': ?phase,
          'agentPhase': ?agentPhase,
          'engine': ?engine,
          'error': ?error,
          'notice': ?notice,
          'selectedMic': ?selectedMic,
          'selectedSpeaker': ?selectedSpeaker,
          'participants': ?participants,
          'quotaCode': ?quotaCode,
          'fallback': ?fallback,
          'utilizationRatio': ?utilizationRatio,
          'resetAt': ?resetAt,
          'periodKey': ?periodKey,
        }),
      );
    } catch (_) {}
  }

  Future<void> dispose() async {
    _disposed = true;
    _debounceTimer?.cancel();
    _debounceTimer = null;
    await _deviceChangeSub?.cancel();
    _deviceChangeSub = null;
  }

  static List<String> normalizeDeviceList(List<String> raw) {
    final result = <String>[defaultDeviceLabel];
    final seen = <String>{defaultDeviceLabel.toLowerCase()};
    for (final entry in raw) {
      final trimmed = entry.trim();
      if (trimmed.isNotEmpty && seen.add(trimmed.toLowerCase())) {
        result.add(trimmed);
      }
    }
    return result;
  }

  static String normalizeLabel(String? raw) {
    final trimmed = raw?.trim() ?? '';
    return trimmed.isEmpty ? defaultDeviceLabel : trimmed;
  }

  static Uint8List wrapPcm16Wav(Uint8List pcm16, int sampleRate) {
    final byteRate = sampleRate * 2;
    final dataSize = pcm16.length;
    final out = Uint8List(44 + dataSize);
    final bd = ByteData.sublistView(out);
    out.setRange(0, 4, ascii.encode('RIFF'));
    bd.setUint32(4, 36 + dataSize, Endian.little);
    out.setRange(8, 12, ascii.encode('WAVE'));
    out.setRange(12, 16, ascii.encode('fmt '));
    bd.setUint32(16, 16, Endian.little);
    bd.setUint16(20, 1, Endian.little);
    bd.setUint16(22, 1, Endian.little);
    bd.setUint32(24, sampleRate, Endian.little);
    bd.setUint32(28, byteRate, Endian.little);
    bd.setUint16(32, 2, Endian.little);
    bd.setUint16(34, 16, Endian.little);
    out.setRange(36, 40, ascii.encode('data'));
    bd.setUint32(40, dataSize, Endian.little);
    out.setRange(44, 44 + dataSize, pcm16);
    return out;
  }
}
