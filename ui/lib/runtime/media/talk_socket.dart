import 'dart:async';
import 'dart:convert';
import 'dart:typed_data';

import 'package:web_socket_channel/web_socket_channel.dart';

import 'package:intochat_os_flutter_shell/runtime/errors/friendly_error_formatter.dart';

import 'talk_ws_io.dart' if (dart.library.js_interop) 'talk_ws_web.dart';

sealed class TalkSocketEvent {
  const TalkSocketEvent();
}

final class TalkStateSocketEvent extends TalkSocketEvent {
  const TalkStateSocketEvent(this.state);
  final String state;
}

final class TalkHeardSocketEvent extends TalkSocketEvent {
  const TalkHeardSocketEvent(this.text);
  final String text;
}

final class TalkReplySocketEvent extends TalkSocketEvent {
  const TalkReplySocketEvent(this.delta);
  final String delta;
}

final class TalkCancelSocketEvent extends TalkSocketEvent {
  const TalkCancelSocketEvent();
}

final class TalkErrorSocketEvent extends TalkSocketEvent {
  const TalkErrorSocketEvent(
    this.message, {
    this.code,
    this.fallback,
    this.utilizationRatio,
    this.resetAt,
    this.periodKey,
  });
  final String message;
  final String? code;
  final String? fallback;
  final double? utilizationRatio;
  final String? resetAt;
  final String? periodKey;
}

abstract interface class TalkSocket {
  Stream<TalkSocketEvent> get events;
  Stream<Uint8List> get audio;
  void sendAudio(Uint8List pcm16);
  void sendControl(String type, {String? text});
  Future<void> close();
}

final class WsTalkSocket implements TalkSocket {
  WsTalkSocket._(this._channel) {
    _sub = _channel.stream.listen(
      _onData,
      onError: (Object err) {
        if (!_events.isClosed) {
          _events.add(
            TalkErrorSocketEvent(
              FriendlyErrorFormatter.format(
                err,
                action: 'keep the voice session connected',
                nothingChanged: false,
              ).summary,
            ),
          );
        }
      },
      onDone: () {
        unawaited(_events.close());
        unawaited(_audio.close());
      },
    );
  }

  static Future<WsTalkSocket> connect(
    Uri uri, {
    Map<String, String> headers = const {},
  }) async {
    final channel = connectTalkWebSocket(uri, headers: headers);
    await channel.ready;
    return WsTalkSocket._(channel);
  }

  final WebSocketChannel _channel;
  final StreamController<TalkSocketEvent> _events =
      StreamController<TalkSocketEvent>.broadcast();
  final StreamController<Uint8List> _audio =
      StreamController<Uint8List>.broadcast();
  StreamSubscription<Object?>? _sub;

  @override
  Stream<TalkSocketEvent> get events => _events.stream;

  @override
  Stream<Uint8List> get audio => _audio.stream;

  void _onData(Object? data) {
    if (data is Uint8List) {
      if (data.isNotEmpty && !_audio.isClosed) _audio.add(data);
      return;
    }
    if (data is List<int>) {
      if (data.isNotEmpty && !_audio.isClosed) {
        _audio.add(Uint8List.fromList(data));
      }
      return;
    }
    if (data is! String || data.isEmpty || _events.isClosed) return;
    try {
      final decoded = jsonDecode(data);
      if (decoded is! Map) return;
      final type = decoded['type']?.toString().toLowerCase() ?? '';
      switch (type) {
        case 'state':
          _events.add(
            TalkStateSocketEvent(decoded['state']?.toString() ?? 'listening'),
          );
        case 'heard':
          final text = decoded['text']?.toString() ?? '';
          if (text.isNotEmpty) _events.add(TalkHeardSocketEvent(text));
        case 'reply':
          final text = decoded['text']?.toString() ?? '';
          if (text.isNotEmpty) _events.add(TalkReplySocketEvent(text));
        case 'cancel' || 'barge_in_ack':
          _events.add(const TalkCancelSocketEvent());
        case 'error':
          final rawRatio = decoded['utilizationRatio'];
          _events.add(
            TalkErrorSocketEvent(
              decoded['message']?.toString() ??
                  decoded['error']?.toString() ??
                  'Voice session error.',
              code: decoded['code']?.toString(),
              fallback: decoded['fallback']?.toString(),
              utilizationRatio: rawRatio is num ? rawRatio.toDouble() : null,
              resetAt: decoded['resetAt']?.toString(),
              periodKey: decoded['periodKey']?.toString(),
            ),
          );
      }
    } catch (_) {}
  }

  @override
  void sendAudio(Uint8List pcm16) {
    if (pcm16.isEmpty) return;
    try {
      _channel.sink.add(pcm16);
    } catch (_) {}
  }

  @override
  void sendControl(String type, {String? text}) {
    try {
      final payload = <String, Object?>{'type': type};
      if (text != null) payload['text'] = text;
      _channel.sink.add(jsonEncode(payload));
    } catch (_) {}
  }

  @override
  Future<void> close() async {
    sendControl('end');
    await _sub?.cancel();
    try {
      await _channel.sink.close();
    } catch (_) {}
    if (!_events.isClosed) await _events.close();
    if (!_audio.isClosed) await _audio.close();
  }
}
