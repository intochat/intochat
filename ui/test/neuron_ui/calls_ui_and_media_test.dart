import 'dart:async';
import 'dart:convert';
import 'dart:typed_data';

import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';

import 'package:intochat_os_flutter_shell/controls/layout/ic_panel.dart';
import 'package:intochat_os_flutter_shell/controls/media/ic_call_dock.dart';
import 'package:intochat_os_flutter_shell/controls/models/ui_models.dart';
import 'package:intochat_os_flutter_shell/runtime/media/audio_out.dart';
import 'package:intochat_os_flutter_shell/runtime/media/call_media_controller.dart';
import 'package:intochat_os_flutter_shell/runtime/media/mic_stream.dart';
import 'package:intochat_os_flutter_shell/runtime/media/talk_socket.dart';
import 'package:intochat_os_flutter_shell/runtime/transport/kernel_client.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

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

  test(
    'CallMediaController forwards mic PCM16, plays reply audio, and flushes on barge-in',
    () async {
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
    },
  );
}

final class _FakeMicStream implements MicStream {
  final StreamController<Uint8List> _ctrl = StreamController<Uint8List>();

  void emit(Uint8List bytes) => _ctrl.add(bytes);

  @override
  Future<List<String>> listInputDevices() async => const ['Test Mic'];

  @override
  Future<Stream<Uint8List>> start({String? deviceLabel}) async => _ctrl.stream;

  @override
  Future<void> stop() async {}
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
