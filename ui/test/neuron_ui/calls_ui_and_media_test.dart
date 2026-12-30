import 'dart:async';
import 'dart:convert';

import 'package:flutter/foundation.dart';
import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:livekit_client/livekit_client.dart';

import 'package:intochat_os_flutter_shell/controls/layout/ic_panel.dart';
import 'package:intochat_os_flutter_shell/controls/media/ic_call_dock.dart';
import 'package:intochat_os_flutter_shell/runtime/host/ic_view_host.dart';
import 'package:intochat_os_flutter_shell/runtime/media/audio_out.dart';
import 'package:intochat_os_flutter_shell/runtime/media/call_media_controller.dart';
import 'package:intochat_os_flutter_shell/runtime/media/call_video_tile.dart';
import 'package:intochat_os_flutter_shell/runtime/media/livekit_call_bridge.dart';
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
                    tooltip: 'Mute Microphone',
                  ),
                  CallDockActionUiModel(
                    key: 'btn:audio-devices',
                    icon: 'sliders-horizontal',
                    tooltip: 'Audio Devices',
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

  testWidgets(
    'CallDockUiNode Copy Link copies invite URI to OS clipboard and dispatches command',
    (tester) async {
      String? clipboardText;
      TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
          .setMockMethodCallHandler(SystemChannels.platform, (call) async {
            if (call.method == 'Clipboard.setData') {
              final args = call.arguments as Map<dynamic, dynamic>;
              clipboardText = args['text']?.toString();
            }
            return null;
          });
      addTearDown(
        () => TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
            .setMockMethodCallHandler(SystemChannels.platform, null),
      );

      final dispatched = <UiCommand>[];
      final intents = <UiIntent>[];
      final parsed = UiNode.parse({
        'kind': 'callDock',
        'key': 'dock:calls',
        'actions': [
          {
            'key': 'btn:copy-link',
            'icon': 'link-2',
            'tooltip': 'Copy Invite Link',
            'label': 'Copy Link',
            'tone': 'neutral',
            'command': {'target': '.', 'signal': 'calls.screen.copy-link'},
            'intent': {
              'intentKind': 'Copy',
              'arg': 'intochat://call/design-sync',
            },
          },
        ],
      });

      await tester.pumpWidget(
        Directionality(
          textDirection: TextDirection.ltr,
          child: IcTheme(
            data: IcThemeData.fromBrightness(Brightness.light),
            child: IcViewHost(
              node: parsed,
              onDispatch: dispatched.add,
              onIntent: intents.add,
            ),
          ),
        ),
      );

      await tester.tap(find.text('Copy Link'));
      await tester.pump();

      expect(clipboardText, 'intochat://call/design-sync');
      expect(intents.map((i) => '${i.kind}:${i.arg}'), [
        'Copy:intochat://call/design-sync',
      ]);
      expect(dispatched.map((c) => c.signal), ['calls.screen.copy-link']);
    },
  );

  testWidgets(
    'CallVideoTile swaps stage panels to live video tracks and reverts cleanly when off',
    (tester) async {
      final tracks = ValueNotifier<List<CallVideoTrackInfo>>(const []);
      addTearDown(tracks.dispose);

      final stageNode = UiNode.parse({
        'kind': 'grid',
        'columns': 2,
        'gap': 14,
        'children': [
          {
            'kind': 'panel',
            'key': 'tile:you',
            'surface': 'default',
            'padding': 16,
            'children': [
              {'kind': 'heading', 'value': 'You', 'level': 3},
              {
                'kind': 'text',
                'value': 'Audio connected · Camera off',
                'tone': 'muted',
              },
            ],
          },
          {
            'kind': 'panel',
            'key': 'tile:peer:Alex',
            'surface': 'default',
            'padding': 16,
            'children': [
              {'kind': 'heading', 'value': 'Alex', 'level': 3},
              {'kind': 'text', 'value': 'Connected', 'tone': 'muted'},
            ],
          },
          {
            'kind': 'panel',
            'key': 'tile:screen:you',
            'surface': 'default',
            'padding': 16,
            'children': [
              {'kind': 'heading', 'value': 'Screen Share', 'level': 3},
              {'kind': 'text', 'value': 'Sharing your screen', 'tone': 'muted'},
            ],
          },
        ],
      });

      await tester.pumpWidget(
        Directionality(
          textDirection: TextDirection.ltr,
          child: IcTheme(
            data: IcThemeData.fromBrightness(Brightness.light),
            child: CallVideoTrackScope(
              videoTracks: tracks,
              videoBuilder: (_, info) => Container(
                key: ValueKey(
                  'live-video:${info.participantKey}:${info.isScreenShare}',
                ),
                alignment: Alignment.center,
                child: Text('LIVE:${info.participantName}'),
              ),
              child: SizedBox(
                width: 900,
                height: 600,
                child: IcViewHost(node: stageNode, onDispatch: (_) {}),
              ),
            ),
          ),
        ),
      );

      // Audio-only: renders clean participant cards, zero video containers
      expect(find.text('Audio connected · Camera off'), findsOneWidget);
      expect(find.byKey(const ValueKey('video:tile:you')), findsNothing);
      expect(find.byKey(const ValueKey('video:tile:peer:Alex')), findsNothing);

      // Enable local camera, remote peer camera, and local screen share
      tracks.value = [
        CallVideoTrackInfo(
          participantKey: 'you',
          participantName: 'You',
          track: _FakeVideoTrack(),
          isLocal: true,
          isScreenShare: false,
        ),
        CallVideoTrackInfo(
          participantKey: 'Alex',
          participantName: 'Alex',
          track: _FakeVideoTrack(),
          isLocal: false,
          isScreenShare: false,
        ),
        CallVideoTrackInfo(
          participantKey: 'you',
          participantName: 'You',
          track: _FakeVideoTrack(),
          isLocal: true,
          isScreenShare: true,
        ),
      ];
      await tester.pump();

      expect(find.byKey(const ValueKey('video:tile:you')), findsOneWidget);
      expect(
        find.byKey(const ValueKey('video:tile:peer:Alex')),
        findsOneWidget,
      );
      expect(
        find.byKey(const ValueKey('video:tile:screen:you')),
        findsOneWidget,
      );
      expect(
        find.byKey(const ValueKey('live-video:you:false')),
        findsOneWidget,
      );
      expect(
        find.byKey(const ValueKey('live-video:Alex:false')),
        findsOneWidget,
      );
      expect(find.byKey(const ValueKey('live-video:you:true')), findsOneWidget);

      // Turn all video off -> reverts cleanly to static participant cards
      tracks.value = const [];
      await tester.pump();

      expect(find.byKey(const ValueKey('video:tile:you')), findsNothing);
      expect(find.text('Audio connected · Camera off'), findsOneWidget);
      expect(find.text('Connected'), findsOneWidget);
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

  test('CallMediaController hot-swaps mic and speaker during WebSocket call and recovers on failure', () async {
    final mic = _FakeMicStream();
    final out = _FakeAudioOut();
    final socket = _FakeTalkSocket();
    final syncedPayloads = <Map<String, dynamic>>[];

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
        if (body['signal'] == 'calls.screen.sync-media' &&
            body['value'] is String) {
          syncedPayloads.add(
            jsonDecode(body['value'] as String) as Map<String, dynamic>,
          );
        }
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
      audioOut: out,
      connectTalk: (_, _) async => socket,
    );

    await controller.startAssistantVoiceCall();
    expect(mic.startedDevices, [null]);

    final stopsBeforeSwitch = mic.stopCount;

    // Live mic hot-swap succeeds without closing socket
    await controller.handleScreenCommand(
      'calls',
      const UiCommand(
        target: '.',
        signal: 'calls.screen.select-mic',
        value: 'AirPods Pro',
      ),
    );
    expect(mic.stopCount, stopsBeforeSwitch + 1);
    expect(mic.startedDevices, [null, 'AirPods Pro']);
    expect(socket.closed, isFalse);

    // Live mic hot-swap failure restores previous mic and keeps call live
    mic.failOnDevice = 'Broken Mic';
    await controller.handleScreenCommand(
      'calls',
      const UiCommand(
        target: '.',
        signal: 'calls.screen.select-mic',
        value: 'Broken Mic',
      ),
    );
    expect(mic.startedDevices.last, 'AirPods Pro');
    expect(socket.closed, isFalse);
    expect(syncedPayloads.last['phase'], 'live');
    expect(syncedPayloads.last['error'], contains('Broken Mic'));

    // Live speaker switch succeeds
    await controller.handleScreenCommand(
      'calls',
      const UiCommand(
        target: '.',
        signal: 'calls.screen.select-speaker',
        value: 'AirPods Pro',
      ),
    );
    expect(out.selectedDevices, ['AirPods Pro']);
    expect(syncedPayloads.last['error'], '');

    // Live speaker switch failure surfaces error and keeps call live
    out.failOnDevice = 'Broken Speaker';
    await controller.handleScreenCommand(
      'calls',
      const UiCommand(
        target: '.',
        signal: 'calls.screen.select-speaker',
        value: 'Broken Speaker',
      ),
    );
    expect(socket.closed, isFalse);
    expect(syncedPayloads.last['phase'], 'live');
    expect(syncedPayloads.last['error'], contains('Broken Speaker'));

    await controller.endCall();
  });

  test('CallMediaController switches mic and speaker on active LiveKit room and recovers on failure', () async {
    final liveKit = _FakeLiveKitCallBridge();
    final syncedPayloads = <Map<String, dynamic>>[];

    final mockHttp = MockClient((req) async {
      if (req.url.path == '/ai/calls/start') {
        return http.Response(
          jsonEncode({'kind': 'peer_room', 'roomId': 'design-sync'}),
          200,
        );
      }
      if (req.url.path == '/ai/calls/join') {
        return http.Response(
          jsonEncode({
            'serverUrl': 'wss://livekit.example.test',
            'token': 'lk-token',
          }),
          200,
        );
      }
      if (req.url.path.endsWith('/act')) {
        final body = jsonDecode(req.body) as Map<String, dynamic>;
        if (body['signal'] == 'calls.screen.sync-media' &&
            body['value'] is String) {
          syncedPayloads.add(
            jsonDecode(body['value'] as String) as Map<String, dynamic>,
          );
        }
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
      mic: _FakeMicStream(),
      audioOut: _FakeAudioOut(),
      liveKit: liveKit,
    );

    await controller.joinGroupRoom('design-sync');
    expect(liveKit.isConnected, isTrue);

    await controller.handleScreenCommand(
      'calls',
      const UiCommand(
        target: '.',
        signal: 'calls.screen.select-mic',
        value: 'Shure MV7',
      ),
    );
    await controller.handleScreenCommand(
      'calls',
      const UiCommand(
        target: '.',
        signal: 'calls.screen.select-speaker',
        value: 'Studio Monitors',
      ),
    );

    expect(liveKit.selectedInputs, ['Shure MV7']);
    expect(liveKit.selectedOutputs, ['Studio Monitors']);

    liveKit.failSpeaker = 'Missing Headset';
    await controller.handleScreenCommand(
      'calls',
      const UiCommand(
        target: '.',
        signal: 'calls.screen.select-speaker',
        value: 'Missing Headset',
      ),
    );
    expect(liveKit.isConnected, isTrue);
    expect(syncedPayloads.last['phase'], 'live');
    expect(syncedPayloads.last['error'], contains('Missing Headset'));

    await controller.dispose();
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
}

final class _FakeMicStream implements MicStream {
  final StreamController<Uint8List> _ctrl =
      StreamController<Uint8List>.broadcast();
  final List<String?> startedDevices = [];
  int stopCount = 0;
  String? failOnDevice;

  void emit(Uint8List bytes) => _ctrl.add(bytes);

  @override
  Future<List<String>> listInputDevices() async => const ['Test Mic'];

  @override
  Future<Stream<Uint8List>> start({String? deviceLabel}) async {
    if (failOnDevice != null && deviceLabel == failOnDevice) {
      throw StateError('Device $deviceLabel disconnected');
    }
    startedDevices.add(deviceLabel);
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
  final List<String?> selectedDevices = [];
  String? failOnDevice;
  int flushCount = 0;
  bool stopped = false;

  @override
  Future<void> start(int sampleRate) async => startedRate = sampleRate;

  @override
  Future<void> setOutputDevice(String? deviceLabel) async {
    if (failOnDevice != null && deviceLabel == failOnDevice) {
      throw StateError('Output $deviceLabel unavailable');
    }
    selectedDevices.add(deviceLabel);
  }

  @override
  void push(Uint8List pcm16) => pushed.add(pcm16);

  @override
  void flush() => flushCount++;

  @override
  Future<void> stop() async => stopped = true;
}

final class _FakeLiveKitCallBridge extends LiveKitCallBridge {
  bool _connected = false;
  final List<String> selectedInputs = [];
  final List<String> selectedOutputs = [];
  String? failSpeaker;

  @override
  bool get isConnected => _connected;

  @override
  Future<void> connect({
    required String serverUrl,
    required String token,
    required bool enableVideo,
    required LiveKitParticipantsChanged onParticipants,
    required LiveKitTranscriptReceived onTranscript,
    required LiveKitAgentPhaseChanged onAgentPhase,
    required LiveKitErrorOccurred onError,
  }) async {
    _connected = true;
    onParticipants(const ['Alex']);
  }

  @override
  Future<void> setAudioInputDevice(String deviceLabel) async {
    selectedInputs.add(deviceLabel);
  }

  @override
  Future<void> setAudioOutputDevice(String deviceLabel) async {
    if (failSpeaker != null && deviceLabel == failSpeaker) {
      throw StateError('Speaker "$deviceLabel" is unavailable.');
    }
    selectedOutputs.add(deviceLabel);
  }

  @override
  Future<void> disconnect() async {
    _connected = false;
  }
}

final class _FakeVideoTrack implements VideoTrack {
  @override
  dynamic noSuchMethod(Invocation invocation) => super.noSuchMethod(invocation);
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
