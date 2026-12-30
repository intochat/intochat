import 'dart:async';
import 'dart:convert';
import 'dart:typed_data';

import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';

import 'package:intochat_os_flutter_shell/controls/layout/ic_panel.dart';
import 'package:intochat_os_flutter_shell/controls/media/ic_call_dock.dart';
import 'package:intochat_os_flutter_shell/runtime/media/audio_out.dart';
import 'package:intochat_os_flutter_shell/runtime/media/call_media_controller.dart';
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
    await controller.dispose();
  });

  test('CallMediaController live-switches mic on WebSocket call without dropping socket or resetting mute', () async {
    final mic = _FakeMicStream(
      devices: ['System Default', 'USB Studio Mic', 'Bluetooth Headset'],
    );
    final out = _FakeAudioOut();
    final lk = _FakeLiveKitBridge();
    final socket = _FakeTalkSocket();
    final acts = <Map<String, dynamic>>[];

    final client = KernelClient(
      baseUri: Uri.parse('http://127.0.0.1:5000'),
      httpClient: MockClient((req) async {
        if (req.url.path == '/ai/calls/start') {
          return http.Response(
            jsonEncode({
              'kind': 'websocket_talk',
              'webSocketUrl': '/ai/talk?conversation=main&ticket=t2',
            }),
            200,
          );
        }
        if (req.url.path.endsWith('/act')) {
          acts.add(jsonDecode(req.body) as Map<String, dynamic>);
        }
        return http.Response('{}', 200);
      }),
      autoAuthenticate: false,
    );

    final controller = CallMediaController(
      client: client,
      mic: mic,
      audioOut: out,
      liveKit: lk,
      connectTalk: (_, _) async => socket,
    );

    await controller.startAssistantVoiceCall();
    // Mute before switching mic
    await controller.handleScreenCommand(
      'calls',
      const UiCommand(target: '.', signal: 'calls.screen.toggle-mute'),
    );
    expect(controller.isMicMuted, isTrue);

    // Switch mic live
    await controller.handleScreenCommand(
      'calls',
      const UiCommand(
        target: '.',
        signal: 'calls.screen.select-mic',
        value: 'USB Studio Mic',
      ),
    );

    expect(socket.closed, isFalse);
    expect(controller.isMicMuted, isTrue);
    expect(mic.startedDevices.last, 'USB Studio Mic');
    expect(mic.stopCount, greaterThanOrEqualTo(1));

    // Muted mic does not transmit audio; unmuting resumes transmission on the same socket
    mic.emit(Uint8List.fromList([1, 2, 3, 4]));
    await Future<void>.delayed(Duration.zero);
    expect(socket.sentAudio, isEmpty);

    await controller.handleScreenCommand(
      'calls',
      const UiCommand(target: '.', signal: 'calls.screen.toggle-mute'),
    );
    mic.emit(Uint8List.fromList([5, 6, 7, 8]));
    await Future<void>.delayed(Duration.zero);
    expect(socket.sentAudio.length, 1);

    // Speaker switch with platform notice surfaces notice in calls.screen.sync-media
    out.nextSwitchResult = const AudioOutputRouteResult.unsupported(
      'OS restricted output routing.',
    );
    await controller.handleScreenCommand(
      'calls',
      const UiCommand(
        target: '.',
        signal: 'calls.screen.select-speaker',
        value: 'USB Headset',
      ),
    );
    expect(
      acts.any(
        (a) =>
            a['signal'] == 'calls.screen.sync-media' &&
            (a['value']?.toString().contains('OS restricted output routing') ??
                false),
      ),
      isTrue,
    );

    await controller.dispose();
  });

  test('CallMediaController recovers to System Default on mic disconnect and debounces OS hot-swap bursts', () async {
    final mic = _FakeMicStream(devices: ['System Default', 'USB Headset Mic']);
    final out = _FakeAudioOut();
    final lk = _FakeLiveKitBridge(
      outputs: ['System Default', 'USB Headset Speaker'],
    );
    final socket = _FakeTalkSocket();
    final acts = <Map<String, dynamic>>[];

    final client = KernelClient(
      baseUri: Uri.parse('http://127.0.0.1:5000'),
      httpClient: MockClient((req) async {
        if (req.url.path == '/ai/calls/start') {
          return http.Response(
            jsonEncode({
              'kind': 'websocket_talk',
              'webSocketUrl': '/ai/talk?conversation=main&ticket=t3',
            }),
            200,
          );
        }
        if (req.url.path.endsWith('/act')) {
          acts.add(jsonDecode(req.body) as Map<String, dynamic>);
        }
        return http.Response('{}', 200);
      }),
      autoAuthenticate: false,
    );

    final controller = CallMediaController(
      client: client,
      mic: mic,
      audioOut: out,
      liveKit: lk,
      connectTalk: (_, _) async => socket,
      deviceChangeDebounce: const Duration(milliseconds: 20),
    );

    await controller.selectMicrophone('USB Headset Mic');
    await controller.startAssistantVoiceCall();
    expect(mic.startedDevices.last, 'USB Headset Mic');

    // Simulate abrupt mic error (headset unplugged)
    mic.emitError(StateError('USB device removed'));
    await Future<void>.delayed(const Duration(milliseconds: 40));

    expect(controller.selectedMic, 'System Default');
    expect(mic.startedDevices.last, 'System Default');
    expect(
      acts.any(
        (a) =>
            a['signal'] == 'calls.screen.sync-media' &&
            (a['value']?.toString().contains('Switched to System Default') ??
                false),
      ),
      isTrue,
    );

    // Simulate burst of 4 OS hot-swap events -> debounced into single sync wave
    acts.clear();
    mic.devices = ['System Default', 'AirPods Pro'];
    lk.outputs = ['System Default', 'AirPods Pro'];
    lk.emitDeviceChange();
    lk.emitDeviceChange();
    lk.emitDeviceChange();
    lk.emitDeviceChange();
    await Future<void>.delayed(const Duration(milliseconds: 60));

    final callsSyncs = acts
        .where((a) => a['signal'] == 'calls.screen.sync-devices')
        .toList();
    final settingsSyncs = acts
        .where((a) => a['signal'] == 'settings.voice.sync-devices')
        .toList();
    expect(callsSyncs.length, 1);
    expect(settingsSyncs.length, 1);
    expect(callsSyncs.first['value']?.toString(), contains('AirPods Pro'));

    await controller.dispose();
  });

  test('CallMediaController routes LiveKit mic/speaker on connect and live switches without dropping room', () async {
    final mic = _FakeMicStream(devices: ['System Default', 'Desk Mic']);
    final out = _FakeAudioOut();
    final lk = _FakeLiveKitBridge(
      outputs: ['System Default', 'Studio Monitors'],
    );
    final client = KernelClient(
      baseUri: Uri.parse('http://127.0.0.1:5000'),
      httpClient: MockClient((req) async {
        if (req.url.path == '/ai/calls/start') {
          return http.Response(
            jsonEncode({'kind': 'peer_room', 'roomId': 'huddle'}),
            200,
          );
        }
        if (req.url.path == '/ai/calls/join') {
          return http.Response(
            jsonEncode({'serverUrl': 'wss://lk.test', 'token': 'tok-1'}),
            200,
          );
        }
        return http.Response('{}', 200);
      }),
      autoAuthenticate: false,
    );

    final controller = CallMediaController(
      client: client,
      mic: mic,
      audioOut: out,
      liveKit: lk,
    );

    await controller.selectMicrophone('Desk Mic');
    await controller.selectSpeaker('Studio Monitors');
    await controller.joinGroupRoom('huddle');

    expect(lk.connectedMic, 'Desk Mic');
    expect(lk.connectedSpeaker, 'Studio Monitors');

    await controller.handleScreenCommand(
      'calls',
      const UiCommand(
        target: '.',
        signal: 'calls.screen.select-mic',
        value: 'System Default',
      ),
    );
    await controller.handleScreenCommand(
      'calls',
      const UiCommand(
        target: '.',
        signal: 'calls.screen.select-speaker',
        value: 'System Default',
      ),
    );

    expect(lk.selectedInputs, contains('System Default'));
    expect(lk.selectedOutputs, contains('System Default'));
    expect(lk.isConnected, isTrue);

    await controller.dispose();
  });

  test('Voice Settings hardware tester streams live mic level and plays speaker test tone locally', () async {
    final mic = _FakeMicStream(devices: ['System Default', 'Podcast Mic']);
    final out = _FakeAudioOut();
    final lk = _FakeLiveKitBridge(outputs: ['System Default', 'Desk DAC']);
    final acts = <Map<String, dynamic>>[];

    final client = KernelClient(
      baseUri: Uri.parse('http://127.0.0.1:5000'),
      httpClient: MockClient((req) async {
        if (req.url.path.endsWith('/act')) {
          acts.add(jsonDecode(req.body) as Map<String, dynamic>);
        }
        return http.Response('{}', 200);
      }),
      autoAuthenticate: false,
    );

    final controller = CallMediaController(
      client: client,
      mic: mic,
      audioOut: out,
      liveKit: lk,
      micTestLevelThrottle: Duration.zero,
    );

    // Select Voice pane -> enumerates devices to Settings
    await controller.handleScreenCommand(
      'settings',
      const UiCommand(
        target: '.',
        signal: 'settings.select-pane',
        value: 'voice',
      ),
    );
    expect(
      acts.any(
        (a) =>
            a['signal'] == 'settings.voice.sync-devices' &&
            (a['value']?.toString().contains('Podcast Mic') ?? false),
      ),
      isTrue,
    );

    // Start mic test and feed non-silent PCM16 samples
    await controller.handleScreenCommand(
      'settings',
      const UiCommand(target: '.', signal: 'settings.voice.toggle-mic-test'),
    );
    final loudPcm = Uint8List(320);
    final bd = ByteData.sublistView(loudPcm);
    for (var i = 0; i < 160; i++) {
      bd.setInt16(i * 2, i.isEven ? 12000 : -12000, Endian.little);
    }
    mic.emit(loudPcm);
    await Future<void>.delayed(Duration.zero);

    expect(
      acts.any(
        (a) =>
            a['signal'] == 'settings.voice.sync-mic-level' &&
            (a['value']?.toString().contains('Input detected') ?? false),
      ),
      isTrue,
    );

    // Play speaker test tone
    await controller.handleScreenCommand(
      'settings',
      const UiCommand(target: '.', signal: 'settings.voice.test-speaker'),
    );
    expect(out.pushed, isNotEmpty);
    expect(
      acts.any((a) => a['signal'] == 'settings.voice.sync-speaker-test'),
      isTrue,
    );

    await controller.dispose();
  });
}

final class _FakeMicStream implements MicStream {
  _FakeMicStream({List<String>? devices}) : devices = devices ?? ['Test Mic'];

  List<String> devices;
  final List<String?> startedDevices = [];
  int stopCount = 0;
  StreamController<Uint8List> _ctrl = StreamController<Uint8List>.broadcast();

  void emit(Uint8List bytes) => _ctrl.add(bytes);
  void emitError(Object err) => _ctrl.addError(err);

  @override
  Future<List<String>> listInputDevices() async => devices;

  @override
  Future<Stream<Uint8List>> start({String? deviceLabel}) async {
    startedDevices.add(deviceLabel);
    _ctrl = StreamController<Uint8List>.broadcast();
    return _ctrl.stream;
  }

  @override
  Future<void> stop() async {
    stopCount++;
  }
}

final class _FakeAudioOut implements AudioOut {
  int? startedRate;
  String? _selectedDevice = 'System Default';
  AudioOutputRouteResult nextSwitchResult = const AudioOutputRouteResult.ok();
  final List<Uint8List> pushed = [];
  int flushCount = 0;
  bool stopped = false;

  @override
  String? get selectedDeviceLabel => _selectedDevice;

  @override
  Future<void> start(int sampleRate, {String? deviceLabel}) async {
    startedRate = sampleRate;
    if (deviceLabel != null) _selectedDevice = deviceLabel;
  }

  @override
  Future<AudioOutputRouteResult> selectOutputDevice(String? deviceLabel) async {
    _selectedDevice = deviceLabel ?? 'System Default';
    return nextSwitchResult;
  }

  @override
  void push(Uint8List pcm16) => pushed.add(pcm16);

  @override
  void flush() => flushCount++;

  @override
  Future<void> stop() async => stopped = true;
}

final class _FakeLiveKitBridge extends LiveKitCallBridge {
  _FakeLiveKitBridge({List<String>? inputs, List<String>? outputs})
    : inputs = inputs ?? ['System Default'],
      outputs = outputs ?? ['System Default'];

  List<String> inputs;
  List<String> outputs;
  final StreamController<void> _deviceChangeCtrl =
      StreamController<void>.broadcast();
  bool _connected = false;
  String? connectedMic;
  String? connectedSpeaker;
  final List<String?> selectedInputs = [];
  final List<String?> selectedOutputs = [];

  void emitDeviceChange() => _deviceChangeCtrl.add(null);

  @override
  bool get isConnected => _connected;

  @override
  Stream<void> get onDeviceChange => _deviceChangeCtrl.stream;

  @override
  Future<List<String>> enumerateAudioInputs() async => inputs;

  @override
  Future<List<String>> enumerateAudioOutputs() async => outputs;

  @override
  Future<void> connect({
    required String serverUrl,
    required String token,
    required bool enableVideo,
    String? selectedMic,
    String? selectedSpeaker,
    bool startMuted = false,
    required LiveKitParticipantsChanged onParticipants,
    required LiveKitTranscriptReceived onTranscript,
    required LiveKitAgentPhaseChanged onAgentPhase,
    required LiveKitErrorOccurred onError,
    LiveKitAudioInterrupted? onAudioInterrupted,
  }) async {
    _connected = true;
    connectedMic = selectedMic;
    connectedSpeaker = selectedSpeaker;
  }

  @override
  Future<bool> selectAudioInput(String? deviceLabel) async {
    selectedInputs.add(deviceLabel);
    return true;
  }

  @override
  Future<AudioOutputRouteResult> selectAudioOutput(String? deviceLabel) async {
    selectedOutputs.add(deviceLabel);
    return const AudioOutputRouteResult.ok();
  }

  @override
  Future<void> setMicEnabled(bool enabled) async {}

  @override
  Future<void> disconnect() async {
    _connected = false;
  }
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
