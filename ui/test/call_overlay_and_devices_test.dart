import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';

import 'package:intochat_os_flutter_shell/src/calls/call_api.dart';
import 'package:intochat_os_flutter_shell/src/calls/call_overlay_shell.dart';
import 'package:intochat_os_flutter_shell/src/calls/media_device_controller.dart';
import 'package:intochat_os_flutter_shell/src/calls/video_call_view.dart';
import 'package:intochat_os_flutter_shell/src/theme/mix/ui_theme.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/chat_call_coordinator.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/chat_workspace_client.dart';
import 'package:livekit_client/livekit_client.dart';

class _StubRoom implements Room {
  @override
  dynamic noSuchMethod(Invocation invocation) => super.noSuchMethod(invocation);
}

void main() {
  test('CallOverlayController transitions between hidden, expanded, and minimizedPip', () {
    final controller = CallOverlayController();
    expect(controller.presentation, CallPresentation.hidden);
    expect(controller.isActive, isFalse);

    controller.showExpanded(
      title: 'Ino Huddle',
      micEnabled: true,
      cameraEnabled: false,
    );
    expect(controller.presentation, CallPresentation.expanded);
    expect(controller.isActive, isTrue);

    controller.minimize();
    expect(controller.presentation, CallPresentation.minimizedPip);

    controller.expand();
    expect(controller.presentation, CallPresentation.expanded);

    controller.hide();
    expect(controller.presentation, CallPresentation.hidden);
    expect(controller.isActive, isFalse);
  });

  testWidgets(
    'MinimizedCallPill renders title and triggers expand, mute, and hangup',
    (tester) async {
      var expanded = false;
      var toggledMic = false;
      var hungUp = false;

      await tester.pumpWidget(
        MaterialApp(
          home: Scaffold(
            body: MinimizedCallPill(
              title: 'Ino & Vlad',
              micEnabled: true,
              onToggleMic: () => toggledMic = true,
              onExpand: () => expanded = true,
              onHangUp: () => hungUp = true,
            ),
          ),
        ),
      );

      expect(find.text('Ino & Vlad'), findsOneWidget);

      await tester.tap(find.byTooltip('Mute microphone'));
      expect(toggledMic, isTrue);

      await tester.tap(find.byTooltip('Expand call'));
      expect(expanded, isTrue);

      await tester.tap(find.byTooltip('End call'));
      expect(hungUp, isTrue);
    },
  );

  test('MediaDeviceController.selectAudioInput delegates to active room switcher and updates selection', () async {
    MediaDevice? switchedTo;
    final stubRoom = _StubRoom();
    final controller = MediaDeviceController(
      room: stubRoom,
      listenDeviceChanges: false,
      audioInputSwitcher: (room, device) async {
        expect(identical(room, stubRoom), isTrue);
        switchedTo = device;
      },
    );
    addTearDown(controller.dispose);

    const usbMic = MediaDevice(
      'mic-usb-2',
      'USB Studio Mic',
      'audioinput',
      'g1',
    );
    await controller.selectAudioInput(usbMic);

    expect(switchedTo, usbMic);
    expect(controller.selectedAudioInput, usbMic);
    expect(controller.lastError, isNull);
  });

  test('MediaDeviceController.resolvePreferredOrDefaultDevice prefers saved preference, then machine default', () {
    const virtualMic = MediaDevice(
      'mic-virtual',
      'Virtual Audio Cable',
      'audioinput',
      'g0',
    );
    const osDefaultMic = MediaDevice(
      'default',
      'Default - Built-in Microphone',
      'audioinput',
      'g1',
    );
    const usbMic = MediaDevice(
      'mic-usb-2',
      'USB Studio Mic',
      'audioinput',
      'g2',
    );
    const devices = [virtualMic, osDefaultMic, usbMic];

    // No preference -> picks OS default device instead of first enumerated virtual device.
    expect(
      MediaDeviceController.resolvePreferredOrDefaultDevice(devices),
      osDefaultMic,
    );

    // Saved preference present -> picks saved preference.
    expect(
      MediaDeviceController.resolvePreferredOrDefaultDevice(
        devices,
        preferredId: usbMic.deviceId,
      ),
      usbMic,
    );

    // Saved preference unplugged -> falls back to OS default device.
    expect(
      MediaDeviceController.resolvePreferredOrDefaultDevice(
        devices,
        preferredId: 'unplugged-mic',
      ),
      osDefaultMic,
    );

    // Label-based OS default fallback when deviceId is platform-specific.
    const winDefaultSpeaker = MediaDevice(
      '{0.0.0.00000000}.{abc}',
      'Default - Realtek Speakers',
      'audiooutput',
      'g3',
    );
    const hdmiSpeaker = MediaDevice(
      '{0.0.0.00000000}.{def}',
      'HDMI Monitor Audio',
      'audiooutput',
      'g4',
    );
    expect(
      MediaDeviceController.resolvePreferredOrDefaultDevice(const [
        hdmiSpeaker,
        winDefaultSpeaker,
      ]),
      winDefaultSpeaker,
    );
  });

  testWidgets(
    'showLiveKitCallOverlay keeps VideoCallView mounted across minimize/expand and notifies onClosed',
    (tester) async {
      tester.view.physicalSize = const Size(900, 640);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);

      final api = CallApi(
        baseUri: Uri.parse('http://localhost:5310'),
        client: MockClient(
          (_) async => http.Response('{"detail":"offline"}', 503),
        ),
      );

      late BuildContext hostContext;
      var underlyingClicks = 0;
      await tester.pumpWidget(
        MaterialApp(
          theme: UiTheme.intochat(Brightness.dark),
          home: Builder(
            builder: (ctx) {
              hostContext = ctx;
              return Scaffold(
                body: Center(
                  child: ElevatedButton(
                    onPressed: () => underlyingClicks++,
                    child: const Text('Underlying Action'),
                  ),
                ),
              );
            },
          ),
        ),
      );

      var closedCount = 0;
      showLiveKitCallOverlay(
        context: hostContext,
        api: api,
        conversationId: 'main',
        callTitle: 'Ino',
        roomId: 'call-main',
        includeIno: true,
        initialVideoEnabled: true,
        onClosed: () => closedCount++,
      );
      await tester.pumpAndSettle();

      final stateBeforeMinimize = tester.state(find.byType(CallStageView));

      await tester.tap(find.text('Minimize'));
      await tester.pumpAndSettle();

      // Minimized pill is shown and underlying app remains interactive.
      expect(find.byType(MinimizedCallPill), findsOneWidget);
      await tester.tap(find.text('Underlying Action'));
      expect(underlyingClicks, 1);

      // Expanding reuses the exact same CallStageView State (preserves devices/timer).
      await tester.tap(find.byTooltip('Expand call'));
      await tester.pumpAndSettle();
      final stateAfterExpand = tester.state(find.byType(CallStageView));
      expect(identical(stateBeforeMinimize, stateAfterExpand), isTrue);

      // Hanging up invokes onClosed.
      await tester.tap(find.text('Leave'));
      await tester.pumpAndSettle();
      expect(closedCount, 1);
    },
  );

  testWidgets(
    'ChatCallCoordinator clears activeCallThreadId when LiveKit call overlay closes',
    (tester) async {
      tester.view.physicalSize = const Size(900, 640);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);

      final api = CallApi(
        baseUri: Uri.parse('http://localhost:5310'),
        client: MockClient((request) async {
          if (request.url.path == '/ai/calls/start') {
            return http.Response(
              jsonEncode({
                'kind': 'peer_room',
                'roomId': 'call-main',
                'includeIno': true,
                'videoEnabled': true,
              }),
              200,
            );
          }
          return http.Response('{"detail":"offline"}', 503);
        }),
      );

      final coordinator = ChatCallCoordinator(callApi: api);
      addTearDown(coordinator.dispose);

      late BuildContext hostContext;
      await tester.pumpWidget(
        MaterialApp(
          theme: UiTheme.intochat(Brightness.dark),
          home: Builder(
            builder: (ctx) {
              hostContext = ctx;
              return const Scaffold(body: SizedBox.expand());
            },
          ),
        ),
      );

      await coordinator.startCall(
        hostContext,
        thread: const ChatShelfThreadDto(
          threadId: 'main',
          kind: ChatThreadKind.ino,
          title: 'Ino',
        ),
        video: true,
      );
      await tester.pumpAndSettle();

      expect(coordinator.activeCallThreadId, 'main');

      await tester.tap(find.text('Leave'));
      await tester.pumpAndSettle();

      expect(coordinator.activeCallThreadId, isNull);
    },
  );

  test(
    'ChatShelfThreadDto parses includeIno from JSON and defaults by kind',
    () {
      const inoDefault = ChatShelfThreadDto(
        threadId: 'main',
        kind: ChatThreadKind.ino,
        title: 'Ino',
      );
      const dmDefault = ChatShelfThreadDto(
        threadId: 'dm-1',
        kind: ChatThreadKind.dm,
        title: 'Alice',
      );
      const roomDefault = ChatShelfThreadDto(
        threadId: 'room-1',
        kind: ChatThreadKind.room,
        title: 'Design Sync',
      );
      expect(inoDefault.includeIno, isTrue);
      expect(dmDefault.includeIno, isFalse);
      expect(roomDefault.includeIno, isFalse);

      final roomWithIno = ChatShelfThreadDto.fromJson(const {
        'id': 'room-ino',
        'kind': 'room',
        'title': 'Team + Ino',
        'includeIno': true,
      });
      expect(roomWithIno.kind, ChatThreadKind.room);
      expect(roomWithIno.includeIno, isTrue);
      expect(roomWithIno.copyWith(title: 'Renamed').includeIno, isTrue);

      final roomPascalIno = ChatShelfThreadDto.fromJson(const {
        'Id': 'room-pascal',
        'Kind': 2,
        'Title': 'Pascal Room',
        'IncludeIno': true,
      });
      expect(roomPascalIno.kind, ChatThreadKind.room);
      expect(roomPascalIno.includeIno, isTrue);

      final roomWithoutIno = ChatShelfThreadDto.fromJson(const {
        'id': 'room-no-ino',
        'kind': 'room',
        'title': 'Private Room',
        'includeIno': false,
      });
      expect(roomWithoutIno.includeIno, isFalse);

      final inoOmitted = ChatShelfThreadDto.fromJson(const {
        'id': 'conv-2',
        'kind': 'ino',
        'title': 'Ino Chat',
      });
      expect(inoOmitted.includeIno, isTrue);
    },
  );

  testWidgets(
    'ChatCallCoordinator passes includeIno: true for shared rooms created with Ino',
    (tester) async {
      tester.view.physicalSize = const Size(900, 640);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);

      final startRequests = <Map<String, dynamic>>[];
      final joinRequests = <Map<String, dynamic>>[];
      final api = CallApi(
        baseUri: Uri.parse('http://localhost:5310'),
        client: MockClient((request) async {
          final body = jsonDecode(request.body) as Map<String, dynamic>;
          if (request.url.path == '/ai/calls/start') {
            startRequests.add(body);
            return http.Response(
              jsonEncode({
                'kind': 'peer_room',
                'roomId': 'call-room-ino',
                'includeIno': body['includeIno'],
                'videoEnabled': body['videoEnabled'],
              }),
              200,
            );
          }
          if (request.url.path == '/ai/calls/join') {
            joinRequests.add(body);
            return http.Response('{"detail":"offline"}', 503);
          }
          return http.Response('{}', 200);
        }),
      );

      final coordinator = ChatCallCoordinator(callApi: api);
      addTearDown(coordinator.dispose);

      late BuildContext hostContext;
      await tester.pumpWidget(
        MaterialApp(
          theme: UiTheme.intochat(Brightness.dark),
          home: Builder(
            builder: (ctx) {
              hostContext = ctx;
              return const Scaffold(body: SizedBox.expand());
            },
          ),
        ),
      );

      await coordinator.startCall(
        hostContext,
        thread: const ChatShelfThreadDto(
          threadId: 'room-ino',
          kind: ChatThreadKind.room,
          title: 'Team + Ino',
          includeIno: true,
        ),
        video: true,
      );
      await tester.pumpAndSettle();

      expect(startRequests.length, 1);
      expect(startRequests.single['conversationId'], 'room-ino');
      expect(startRequests.single['includeIno'], isTrue);
      expect(startRequests.single['videoEnabled'], isTrue);
      expect(joinRequests.length, 1);
      expect(joinRequests.single['includeIno'], isTrue);

      await tester.tap(find.text('Leave'));
      await tester.pumpAndSettle();
    },
  );
}
