import 'dart:async';
import 'dart:convert';
import 'dart:typed_data';

import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';

import 'package:intochat_os_flutter_shell/controls/layout/ic_panel.dart';
import 'package:intochat_os_flutter_shell/controls/media/ic_call_dock.dart';
import 'package:intochat_os_flutter_shell/runtime/host/ic_view_host.dart';
import 'package:intochat_os_flutter_shell/runtime/media/audio_out.dart';
import 'package:intochat_os_flutter_shell/runtime/media/call_media_controller.dart';
import 'package:intochat_os_flutter_shell/runtime/media/mic_stream.dart';
import 'package:intochat_os_flutter_shell/runtime/media/talk_socket.dart';
import 'package:intochat_os_flutter_shell/runtime/transport/kernel_client.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

void main() {
  testWidgets(
    'IcSplitPane honors Ratio 0.70 when shellFrame is true and leadingExtent is 0',
    (tester) async {
      tester.view.physicalSize = const Size(1000, 600);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.reset);
      await tester.pumpWidget(
        Directionality(
          textDirection: TextDirection.ltr,
          child: IcTheme(
            data: IcThemeData.fromBrightness(Brightness.dark),
            child: const SizedBox(
              width: 1000,
              height: 600,
              child: IcSplitPane(
                ratio: 0.70,
                leadingExtent: 0,
                shellFrame: true,
                leading: SizedBox(key: Key('stage')),
                trailing: SizedBox(key: Key('transcript')),
              ),
            ),
          ),
        ),
      );

      final stageWidth = tester.getSize(find.byKey(const Key('stage'))).width;
      final transcriptWidth = tester
          .getSize(find.byKey(const Key('transcript')))
          .width;
      expect(stageWidth, greaterThan(620));
      expect(transcriptWidth, lessThan(340));
    },
  );

  testWidgets(
    'IcCallDock renders icon-only and labeled controls cleanly with zero overflow',
    (tester) async {
      String? clicked;
      await tester.pumpWidget(
        Directionality(
          textDirection: TextDirection.ltr,
          child: IcTheme(
            data: IcThemeData.fromBrightness(Brightness.dark),
            child: SizedBox(
              width: 720,
              height: 120,
              child: IcCallDock(
                actions: const [
                  CallDockActionUiModel(
                    key: 'btn:mic',
                    icon: 'mic',
                    tooltip: 'Microphone',
                  ),
                  CallDockActionUiModel(
                    key: 'btn:video',
                    icon: 'video',
                    tooltip: 'Camera',
                  ),
                  CallDockActionUiModel(
                    key: 'btn:share',
                    icon: 'monitor-up',
                    tooltip: 'Share Screen',
                  ),
                  CallDockActionUiModel(
                    key: 'btn:record',
                    icon: 'disc',
                    tooltip: 'Record',
                  ),
                  CallDockActionUiModel(
                    key: 'btn:copy-link',
                    icon: 'link-2',
                    tooltip: 'Copy Invite Link',
                    label: 'Copy Link',
                  ),
                  CallDockActionUiModel(
                    key: 'btn:end',
                    icon: 'phone-off',
                    tooltip: 'End Call',
                    label: 'End Call',
                    tone: 'danger',
                  ),
                ],
                onAction: (a) => clicked = a.key,
              ),
            ),
          ),
        ),
      );

      expect(find.text('Copy Link'), findsOneWidget);
      expect(find.text('End Call'), findsOneWidget);
      await tester.tap(find.text('End Call'));
      expect(clicked, 'btn:end');
    },
  );

  test('CallMediaController forwards mic PCM16, plays reply audio, and flushes on barge-in', () async {
    final mic = _FakeMicStream();
    final out = _FakeAudioOut();
    final socket = _FakeTalkSocket();
    final mockHttp = MockClient((req) async {
      if (req.url.path == '/ai/calls/start') {
        return http.Response(
          jsonEncode({
            'kind': 'websocket_talk',
            'webSocketUrl': '/ai/talk?conversation=main&ticket=t1',
          }),
          200,
        );
      }
      return http.Response('{}', 200);
    });
    final client = KernelClient(
      baseUri: Uri.parse('http://127.0.0.1:5000'),
      httpClient: mockHttp,
      autoAuthenticate: false,
    );

    final controller = CallMediaController(
      client: client,
      mic: mic,
      audioOut: out,
      connectTalk: (_, _) async => socket,
    );

    await controller.startAssistantVoiceCall();
    expect(out.startedRate, 24000);

    final micChunk = Uint8List.fromList([1, 2, 3, 4]);
    mic.emit(micChunk);
    await Future<void>.delayed(Duration.zero);
    expect(socket.sentAudio, [micChunk]);

    final replyChunk = Uint8List.fromList([9, 8, 7, 6]);
    socket.emitAudio(replyChunk);
    await Future<void>.delayed(Duration.zero);
    expect(out.pushed, [replyChunk]);

    controller.interruptAssistant();
    expect(out.flushCount, 1);
    expect(socket.sentControls, contains('barge_in'));

    await controller.endCall();
    expect(out.stopped, isTrue);
    expect(socket.closed, isTrue);
  });

  test('CallMediaController chat dictation posts raw audio/wav and handles 503 gracefully', () async {
    final mic = _FakeMicStream();
    String? transcribeContentType;
    String? dispatchedSignal;
    String? dispatchedValue;
    var failTranscribe = false;

    final mockHttp = MockClient((req) async {
      if (req.url.path == '/ai/transcribe') {
        transcribeContentType = req.headers['content-type'];
        if (failTranscribe) {
          return http.Response(
            jsonEncode({'error': 'No speech-to-text model ready.'}),
            503,
          );
        }
        return http.Response(
          jsonEncode({
            'text': 'Hello from dictation',
            'modelId': 'moonshine-tiny',
          }),
          200,
        );
      }
      if (req.url.path.endsWith('/act')) {
        final body = jsonDecode(req.body) as Map<String, dynamic>;
        dispatchedSignal = body['signal']?.toString();
        dispatchedValue = body['value']?.toString();
        return http.Response('{}', 200);
      }
      return http.Response('{}', 200);
    });

    final client = KernelClient(
      baseUri: Uri.parse('http://127.0.0.1:5000'),
      httpClient: mockHttp,
      autoAuthenticate: false,
    );
    final controller = CallMediaController(
      client: client,
      mic: mic,
      audioOut: _FakeAudioOut(),
    );

    // Start & stop dictation -> raw audio/wav POST + chat.screen.send
    await controller.handleScreenCommand(
      'ino',
      const UiCommand(target: '.', signal: 'chat.screen.toggle-voice'),
    );
    mic.emit(Uint8List(640));
    await Future<void>.delayed(Duration.zero);
    await controller.handleScreenCommand(
      'ino',
      const UiCommand(target: '.', signal: 'chat.screen.toggle-voice'),
    );

    expect(transcribeContentType, 'audio/wav');
    expect(dispatchedSignal, 'chat.screen.send');
    expect(dispatchedValue, 'Hello from dictation');

    // 503 error does not throw unhandled exception
    failTranscribe = true;
    dispatchedSignal = null;
    await controller.handleScreenCommand(
      'ino',
      const UiCommand(target: '.', signal: 'chat.screen.toggle-voice'),
    );
    mic.emit(Uint8List(640));
    await Future<void>.delayed(Duration.zero);
    await controller.handleScreenCommand(
      'ino',
      const UiCommand(target: '.', signal: 'chat.screen.toggle-voice'),
    );
    expect(dispatchedSignal, isNull);
  });

  test(
    'CallMediaController hot-swaps mic during call and flushes incremental captions under Ino',
    () async {
      final mic = _FakeMicStream();
      final out = _FakeAudioOut();
      final socket = _FakeTalkSocket();
      final acts = <(String signal, String? value)>[];

      final mockHttp = MockClient((req) async {
        if (req.url.path == '/ai/calls/start') {
          return http.Response(
            jsonEncode({
              'kind': 'websocket_talk',
              'webSocketUrl': '/ai/talk?conversation=main&ticket=t1',
            }),
            200,
          );
        }
        if (req.url.path.endsWith('/act')) {
          final body = jsonDecode(req.body) as Map<String, dynamic>;
          acts.add((
            body['signal']?.toString() ?? '',
            body['value']?.toString(),
          ));
        }
        return http.Response('{}', 200);
      });

      final client = KernelClient(
        baseUri: Uri.parse('http://127.0.0.1:5000'),
        httpClient: mockHttp,
        autoAuthenticate: false,
      );
      final controller = CallMediaController(
        client: client,
        mic: mic,
        audioOut: out,
        connectTalk: (_, _) async => socket,
      );

      await controller.startAssistantVoiceCall();
      expect(mic.startedDevices.last, isNull);

      await controller.handleScreenCommand(
        'calls',
        const UiCommand(
          target: '.',
          signal: 'calls.screen.select-mic',
          value: 'Studio USB Mic',
        ),
      );
      expect(mic.stopCount, greaterThanOrEqualTo(1));
      expect(mic.startedDevices.last, 'Studio USB Mic');

      socket.emitEvent(const TalkReplySocketEvent('Hello from PGX Spark.'));
      await Future<void>.delayed(Duration.zero);
      expect(
        acts.any(
          (a) =>
              a.$1 == 'calls.screen.append-utterance' &&
              a.$2 == 'Ino|Hello from PGX Spark.',
        ),
        isTrue,
      );

      await controller.endCall();
    },
  );

  testWidgets(
    'IcViewHost renders Calls lobby and active stage Rows with Align=start Columns and zero BoxConstraints infinite-width exceptions',
    (tester) async {
      tester.view.physicalSize = const Size(1160, 774);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.reset);

      final lobbyView = UiNode.parse({
        'kind': 'column',
        'align': 'stretch',
        'gap': 16.0,
        'children': [
          {
            'kind': 'row',
            'gap': 16.0,
            'extents': [0.0, 1.0],
            'children': [
              {'kind': 'badge', 'label': 'Ino', 'tone': 'info'},
              {
                'kind': 'column',
                'align': 'start',
                'gap': 4.0,
                'children': [
                  {
                    'kind': 'heading',
                    'value': 'Voice Call with Ino',
                    'level': 2,
                  },
                  {
                    'kind': 'text',
                    'value':
                        'Full-duplex PersonaPlex voice conversation or end-to-end encrypted group audio and video room.',
                  },
                ],
              },
            ],
          },
          {
            'kind': 'row',
            'gap': 12.0,
            'extents': [1.0, 0.0],
            'children': [
              {
                'kind': 'column',
                'align': 'start',
                'gap': 4.0,
                'children': [
                  {'kind': 'text', 'value': 'ACTIVE AUDIO HARDWARE'},
                  {
                    'kind': 'text',
                    'value':
                        'Mic: Loop120 by Shokz Studio Array · Speaker: System Default',
                  },
                ],
              },
              {
                'kind': 'button',
                'key': 'btn:lobby-devices',
                'label': 'Audio & Camera Devices',
              },
            ],
          },
        ],
      });

      await tester.pumpWidget(
        Directionality(
          textDirection: TextDirection.ltr,
          child: IcTheme(
            data: IcThemeData.fromBrightness(Brightness.dark),
            child: SizedBox(
              width: 780,
              height: 600,
              child: IcViewHost(
                node: lobbyView,
                onDispatch: (_) {},
              ),
            ),
          ),
        ),
      );
      await tester.pump();

      expect(tester.takeException(), isNull);
      expect(find.text('Voice Call with Ino'), findsOneWidget);
      expect(find.text('Audio & Camera Devices'), findsOneWidget);
    },
  );
}

final class _FakeMicStream implements MicStream {
  StreamController<Uint8List> _ctrl = StreamController<Uint8List>.broadcast();
  final List<String?> startedDevices = [];
  int stopCount = 0;

  void emit(Uint8List bytes) => _ctrl.add(bytes);

  @override
  Future<List<String>> listInputDevices() async => const ['Test Mic', 'Studio USB Mic'];

  @override
  Future<Stream<Uint8List>> start({String? deviceLabel}) async {
    startedDevices.add(deviceLabel);
    if (_ctrl.isClosed) {
      _ctrl = StreamController<Uint8List>.broadcast();
    }
    return _ctrl.stream;
  }

  @override
  Future<void> stop() async {
    stopCount++;
  }
}

final class _FakeAudioOut implements AudioOut {
  int? startedRate;
  final List<Uint8List> pushed = [];
  int flushCount = 0;
  bool stopped = false;

  @override
  Future<void> start(int sampleRate) async => startedRate = sampleRate;

  @override
  void push(Uint8List pcm16) => pushed.add(pcm16);

  @override
  void flush() => flushCount++;

  @override
  Future<void> stop() async => stopped = true;
}

final class _FakeTalkSocket implements TalkSocket {
  final StreamController<TalkSocketEvent> _events =
      StreamController<TalkSocketEvent>.broadcast();
  final StreamController<Uint8List> _audio =
      StreamController<Uint8List>.broadcast();
  final List<Uint8List> sentAudio = [];
  final List<String> sentControls = [];
  bool closed = false;

  void emitAudio(Uint8List bytes) => _audio.add(bytes);

  void emitEvent(TalkSocketEvent ev) => _events.add(ev);

  @override
  Stream<TalkSocketEvent> get events => _events.stream;

  @override
  Stream<Uint8List> get audio => _audio.stream;

  @override
  void sendAudio(Uint8List pcm16) => sentAudio.add(pcm16);

  @override
  void sendControl(String type, {String? text}) => sentControls.add(type);

  @override
  Future<void> close() async {
    closed = true;
    await _events.close();
    await _audio.close();
  }
}
