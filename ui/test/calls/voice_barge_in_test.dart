import 'dart:async';
import 'dart:convert';
import 'dart:typed_data';

import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/src/calls/call_api.dart';
import 'package:intochat_os_flutter_shell/src/calls/call_stage_view.dart';
import 'package:intochat_os_flutter_shell/src/calls/livekit_call_controller.dart';
import 'package:intochat_os_flutter_shell/src/calls/talk_call_session_controller.dart';
import 'package:intochat_os_flutter_shell/src/widgets/voice/audio_out.dart';
import 'package:intochat_os_flutter_shell/src/widgets/voice/mic_stream.dart';
import 'package:intochat_os_flutter_shell/src/widgets/voice/talk_socket.dart';
import 'package:stream_channel/stream_channel.dart';
import 'package:web_socket_channel/web_socket_channel.dart';

void main() {
  group('sanitizeCallTranscriptText', () {
    test('keeps plain spoken text and normalizes whitespace', () {
      expect(sanitizeCallTranscriptText('  Hello   world.  '), 'Hello world.');
    });

    test('drops raw JSON objects, arrays, and tool envelopes', () {
      expect(
        sanitizeCallTranscriptText('{"name":"screen_compose","arguments":{}}'),
        isNull,
      );
      expect(
        sanitizeCallTranscriptText('[{"type":"tool_call","id":"1"}]'),
        isNull,
      );
      expect(
        sanitizeCallTranscriptText('<tool_call>{"name":"foo"}</tool_call>'),
        isNull,
      );
      expect(sanitizeCallTranscriptText('```json\n{"a":1}\n```'), isNull);
    });
  });

  group('LiveKitCallController turnEpoch barge-in', () {
    test(
      'blocks stale speaking events until turnEpoch > interruptedEpoch',
      () async {
        final published = <Map<String, dynamic>>[];
        final controller = LiveKitCallController(
          api: CallApi(baseUri: Uri.parse('http://localhost:0')),
          conversationId: 'c1',
          hostBrain: 'brain-1',
          callTitle: 'Ino',
          dataPublisher: (bytes, {String? topic, bool? reliable}) async {
            published.add(
              jsonDecode(utf8.decode(bytes)) as Map<String, dynamic>,
            );
          },
        );
        addTearDown(controller.dispose);

        void sendState(String state, int? epoch) {
          final map = <String, dynamic>{'type': 'state', 'state': state};
          if (epoch != null) map['turnEpoch'] = epoch;
          controller.handleDataReceived(
            topic: kInoCallEventsTopic,
            data: utf8.encode(jsonEncode(map)),
          );
        }

        sendState('speaking', 1);
        expect(controller.currentTurnEpoch, 1);
        expect(controller.inoState, 'speaking');
        expect(controller.isInoPlayoutBlockedByInterrupt, isFalse);

        await controller.sendInterrupt();
        expect(controller.inoState, 'listening');
        expect(controller.isInoPlayoutBlockedByInterrupt, isTrue);
        expect(published.last['type'], 'interrupt');

        // Stale speaking event for epoch 1 must be ignored.
        sendState('speaking', 1);
        expect(controller.inoState, 'listening');
        expect(controller.isInoPlayoutBlockedByInterrupt, isTrue);

        // Newer speaking event for epoch 2 unblocks playout.
        sendState('speaking', 2);
        expect(controller.currentTurnEpoch, 2);
        expect(controller.inoState, 'speaking');
        expect(controller.isInoPlayoutBlockedByInterrupt, isFalse);
      },
    );
  });

  group('TalkCallSessionController epoch-gated PCM drop', () {
    test(
      'drops in-flight PCM after sendInterrupt until next speaking turn',
      () async {
        final serverToClient = StreamChannelController<dynamic>(sync: true);
        final fakeChannel = _FakeWebSocketChannel(serverToClient.foreign);
        final socket = TalkSocket(fakeChannel);
        final out = _RecordingAudioOut();
        final mic = _FakeMicStream();

        final controller = TalkCallSessionController(
          conversationId: 'c1',
          callTitle: 'Ino',
          connectSocket: () async => socket,
          mic: mic,
          out: out,
        );
        addTearDown(() async {
          await controller.disconnect();
          controller.dispose();
          await serverToClient.local.sink.close();
        });

        await controller.connect();

        // Turn 1 speaking
        serverToClient.local.sink.add(
          jsonEncode({'type': 'state', 'state': 'speaking'}),
        );
        serverToClient.local.sink.add(Uint8List.fromList([1, 2, 3, 4]));
        expect(out.pushed.length, 1);

        // Interrupt -> flush + gate subsequent PCM
        await controller.sendInterrupt();
        expect(out.flushCount, 1);
        expect(controller.isAudioGated, isTrue);

        // In-flight PCM from interrupted turn must be dropped
        serverToClient.local.sink.add(Uint8List.fromList([5, 6, 7, 8]));
        expect(out.pushed.length, 1);

        // Next speaking turn opens the gate
        serverToClient.local.sink.add(
          jsonEncode({'type': 'state', 'state': 'speaking'}),
        );
        expect(controller.isAudioGated, isFalse);
        serverToClient.local.sink.add(Uint8List.fromList([9, 10, 11, 12]));
        expect(out.pushed.length, 2);
      },
    );
  });
}

class _RecordingAudioOut implements AudioOut {
  final List<Uint8List> pushed = <Uint8List>[];
  int flushCount = 0;

  @override
  Future<void> start(int sampleRate) async {}

  @override
  void push(Uint8List pcm16) => pushed.add(pcm16);

  @override
  void flush() => flushCount++;

  @override
  Future<void> playClip(Uint8List wav) async {}

  @override
  Future<void> stop() async {}
}

class _FakeMicStream implements MicStream {
  @override
  Future<Stream<Uint8List>> start() async => const Stream<Uint8List>.empty();

  @override
  Future<void> stop() async {}
}

class _FakeWebSocketChannel extends StreamChannelMixin<dynamic>
    implements WebSocketChannel {
  _FakeWebSocketChannel(this._inner);
  final StreamChannel<dynamic> _inner;

  @override
  Stream<dynamic> get stream => _inner.stream;

  @override
  WebSocketSink get sink => _FakeWebSocketSink(_inner.sink);

  @override
  int? get closeCode => null;

  @override
  String? get closeReason => null;

  @override
  String? get protocol => null;

  @override
  Future<void> get ready => Future<void>.value();
}

class _FakeWebSocketSink implements WebSocketSink {
  _FakeWebSocketSink(this._inner);
  final StreamSink<dynamic> _inner;

  @override
  void add(dynamic data) => _inner.add(data);

  @override
  void addError(Object error, [StackTrace? stackTrace]) =>
      _inner.addError(error, stackTrace);

  @override
  Future<dynamic> addStream(Stream<dynamic> stream) => _inner.addStream(stream);

  @override
  Future<dynamic> close([int? closeCode, String? closeReason]) =>
      _inner.close();

  @override
  Future<dynamic> get done => _inner.done;
}
