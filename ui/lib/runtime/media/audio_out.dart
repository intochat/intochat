import 'dart:async';
import 'dart:collection';
import 'dart:convert';
import 'dart:typed_data';

import 'package:audioplayers/audioplayers.dart';

final class AudioOutputRouteResult {
  const AudioOutputRouteResult({required this.applied, this.notice});

  const AudioOutputRouteResult.ok() : applied = true, notice = null;

  const AudioOutputRouteResult.unsupported(String message)
    : applied = false,
      notice = message;

  final bool applied;
  final String? notice;
}

abstract interface class AudioOut {
  String? get selectedDeviceLabel;
  Future<void> start(int sampleRate, {String? deviceLabel});
  Future<AudioOutputRouteResult> selectOutputDevice(String? deviceLabel);
  void push(Uint8List pcm16);
  void flush();
  Future<void> stop();
}

final class NoopAudioOut implements AudioOut {
  const NoopAudioOut();

  @override
  String? get selectedDeviceLabel => 'System Default';

  @override
  Future<void> start(int sampleRate, {String? deviceLabel}) async {}

  @override
  Future<AudioOutputRouteResult> selectOutputDevice(
    String? deviceLabel,
  ) async => const AudioOutputRouteResult.ok();

  @override
  void push(Uint8List pcm16) {}

  @override
  void flush() {}

  @override
  Future<void> stop() async {}
}

final class AudioPlayersAudioOut implements AudioOut {
  static const int _minBatchMs = 180;

  AudioPlayer? _player;
  StreamSubscription<void>? _completeSub;
  int _sampleRate = 24000;
  int _generation = 0;
  bool _playing = false;
  String _deviceLabel = 'System Default';
  final BytesBuilder _pending = BytesBuilder(copy: false);
  final Queue<Uint8List> _queue = Queue<Uint8List>();
  Timer? _flushTimer;

  int get _minBatchBytes => (_sampleRate * 2 * _minBatchMs) ~/ 1000;

  @override
  String get selectedDeviceLabel => _deviceLabel;

  @override
  Future<void> start(int sampleRate, {String? deviceLabel}) async {
    final opGen = ++_generation;
    await stop();
    if (opGen != _generation) return;
    _sampleRate = sampleRate > 0 ? sampleRate : 24000;
    if (deviceLabel != null && deviceLabel.trim().isNotEmpty) {
      _deviceLabel = deviceLabel.trim();
    }
    try {
      final player = AudioPlayer();
      await player.setReleaseMode(ReleaseMode.stop);
      if (opGen != _generation) {
        await player.dispose();
        return;
      }
      _completeSub = player.onPlayerComplete.listen((_) {
        _playing = false;
        unawaited(_drainNext(_generation));
      });
      _player = player;
    } catch (_) {
      _player = null;
    }
  }

  @override
  Future<AudioOutputRouteResult> selectOutputDevice(String? deviceLabel) async {
    final normalized = (deviceLabel == null || deviceLabel.trim().isEmpty)
        ? 'System Default'
        : deviceLabel.trim();
    _deviceLabel = normalized;
    if (normalized.toLowerCase() == 'system default') {
      return const AudioOutputRouteResult.ok();
    }
    return AudioOutputRouteResult.unsupported(
      'Direct Voice playback uses System Default on this platform; switch your OS output device to route audio to "$normalized".',
    );
  }

  @override
  void push(Uint8List pcm16) {
    if (pcm16.isEmpty) return;
    _pending.add(pcm16);
    if (_pending.length >= _minBatchBytes) {
      _enqueuePending();
      return;
    }
    _flushTimer ??= Timer(const Duration(milliseconds: 120), _enqueuePending);
  }

  void _enqueuePending() {
    _flushTimer?.cancel();
    _flushTimer = null;
    if (_pending.isEmpty) return;
    final raw = _pending.takeBytes();
    _queue.add(_wrapWav(raw, _sampleRate));
    if (!_playing) {
      unawaited(_drainNext(_generation));
    }
  }

  Future<void> _drainNext(int gen) async {
    if (gen != _generation || _playing || _queue.isEmpty) return;
    final player = _player;
    if (player == null) {
      _queue.clear();
      return;
    }
    final wav = _queue.removeFirst();
    _playing = true;
    try {
      await player.play(BytesSource(wav, mimeType: 'audio/wav'));
    } catch (_) {
      _playing = false;
    }
  }

  @override
  void flush() {
    _generation++;
    _flushTimer?.cancel();
    _flushTimer = null;
    _pending.clear();
    _queue.clear();
    _playing = false;
    final player = _player;
    if (player != null) {
      unawaited(player.stop().catchError((Object _) {}));
    }
  }

  @override
  Future<void> stop() async {
    flush();
    await _completeSub?.cancel();
    _completeSub = null;
    final player = _player;
    _player = null;
    if (player != null) {
      try {
        await player.dispose();
      } catch (_) {}
    }
  }

  static Uint8List _wrapWav(Uint8List pcm16, int sampleRate) {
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
