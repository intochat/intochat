import 'dart:async';
import 'dart:convert';
import 'dart:typed_data';

import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:intochat_os_flutter_shell/runtime/media/audio_out.dart';
import 'package:intochat_os_flutter_shell/runtime/media/call_media_controller.dart';
import 'package:intochat_os_flutter_shell/runtime/media/mic_stream.dart';
import 'package:intochat_os_flutter_shell/runtime/media/talk_socket.dart';
import 'package:intochat_os_flutter_shell/runtime/transport/kernel_client.dart';

final class _FakeMicStream implements MicStream {
  final StreamController<Uint8List> _controller =
      StreamController<Uint8List>.broadcast();

  @override
  Future<List<String>> listInputDevices() async => const ['System Default'];

  @override
  Future<Stream<Uint8List>> start({String? deviceLabel}) async =>
      _controller.stream;

  @override
  Future<void> stop() async {}
}

final class _FakeAudioOut implements AudioOut {
  String? _selectedDevice;

  @override
  String? get selectedDeviceLabel => _selectedDevice;

  @override
  void flush() {}

  @override
  void push(Uint8List pcm16) {}

  @override
  Future<void> start(int sampleRate, {String? deviceLabel}) async {
    _selectedDevice = deviceLabel;
  }

  @override
  Future<AudioOutputRouteResult> selectOutputDevice(String? deviceLabel) async {
    _selectedDevice = deviceLabel;
    return const AudioOutputRouteResult.ok();
  }

  @override
  Future<void> stop() async {}
}

final class _FakeTalkSocket implements TalkSocket {
  final StreamController<TalkSocketEvent> eventsController =
      StreamController<TalkSocketEvent>.broadcast();
  final StreamController<Uint8List> audioController =
      StreamController<Uint8List>.broadcast();

  @override
  Stream<TalkSocketEvent> get events => eventsController.stream;

  @override
  Stream<Uint8List> get audio => audioController.stream;

  @override
  void sendAudio(Uint8List pcm16) {}

  @override
  void sendControl(String type, {String? text}) {}

  @override
  Future<void> close() async {
    await eventsController.close();
    await audioController.close();
  }
}

void main() {
  test('CallMediaController forwards structured TalkErrorSocketEvent quota fields to calls.screen.sync-media', () async {
    final dispatchedBodies = <Map<String, dynamic>>[];
    final mockHttp = MockClient((http.Request req) async {
      if (req.url.path == '/ai/calls/start') {
        return http.Response(
          jsonEncode({'kind': 'websocket_talk', 'webSocketUrl': '/ai/talk'}),
          200,
        );
      }
      if (req.body.isNotEmpty) {
        final decoded = jsonDecode(req.body);
        if (decoded is Map<String, dynamic>) {
          dispatchedBodies.add(decoded);
        }
      }
      return http.Response('{}', 200);
    });

    final client = KernelClient(
      baseUri: Uri.parse('http://127.0.0.1:4100'),
      httpClient: mockHttp,
    );
    final socket = _FakeTalkSocket();
    final controller = CallMediaController(
      client: client,
      mic: _FakeMicStream(),
      audioOut: _FakeAudioOut(),
      connectTalk: (uri, headers) async => socket,
    );

    await controller.startAssistantVoiceCall();

    socket.eventsController.add(
      const TalkErrorSocketEvent(
        'Monthly included compute allowance reached.',
        code: 'quota_exceeded',
        fallback: 'byo_key',
        utilizationRatio: 1.0,
        resetAt: '2026-05-01T00:00:00Z',
        periodKey: '2026-04',
      ),
    );
    await Future<void>.delayed(const Duration(milliseconds: 20));

    final syncEvents = dispatchedBodies
        .where((e) => e['signal'] == 'calls.screen.sync-media')
        .map((e) => jsonDecode(e['value']! as String) as Map<String, dynamic>)
        .toList();

    final quotaEvent = syncEvents.lastWhere(
      (e) => e['quotaCode'] == 'quota_exceeded',
    );
    expect(quotaEvent['fallback'], 'byo_key');
    expect(quotaEvent['utilizationRatio'], 1.0);
    expect(quotaEvent['resetAt'], '2026-05-01T00:00:00Z');
    expect(quotaEvent['periodKey'], '2026-04');

    await controller.dispose();
  });
}
