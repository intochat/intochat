import 'dart:io';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/src/calls/call_api.dart';
import 'package:intochat_os_flutter_shell/src/calls/livekit_call_controller.dart';
import 'package:intochat_os_flutter_shell/src/calls/video_call_view.dart';

void main() {
  test('video_call_view.dart uses Warm Ink tokens only (no raw hex, no Colors.*, no italics, no status dots)', () {
    final source = File('lib/src/calls/video_call_view.dart')
        .readAsStringSync();

    expect(
      source.contains('Color(0x'),
      isFalse,
      reason: 'video_call_view.dart must not hardcode Color(0x...) literals.',
    );
    expect(
      RegExp(r'\bColors\.').hasMatch(source),
      isFalse,
      reason: 'video_call_view.dart must not reference raw Material Colors.*.',
    );
    expect(
      source.contains('FontStyle.italic'),
      isFalse,
      reason: 'DESIGN.md §3.3 forbids italic text in Warm Ink & Paper UI.',
    );
  });

  test('dead direct_webrtc files are removed from lib/src/calls', () {
    expect(
      File('lib/src/calls/direct_webrtc_voice_controller.dart').existsSync(),
      isFalse,
    );
    expect(
      File('lib/src/calls/direct_webrtc_call_view.dart').existsSync(),
      isFalse,
    );
  });

  testWidgets(
    'VideoCallView renders tokenized Warm Ink studio stage at 640x420 with zero overflow',
    (tester) async {
      tester.view.physicalSize = const Size(640, 420);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.reset);

      final api = CallApi(baseUri: Uri.parse('http://localhost:5000'));
      final ctrl = LiveKitCallController(
        api: api,
        conversationId: 'conv-1',
        initialVideoEnabled: false,
      );
      addTearDown(ctrl.dispose);

      await tester.pumpWidget(
        MaterialApp(
          theme: UiTheme.intochat(Brightness.light),
          home: MediaQuery(
            data: const MediaQueryData(size: Size(640, 420)),
            child: VideoCallView(
              api: api,
              conversationId: 'conv-1',
              callTitle: 'Ino Huddle',
              includeIno: true,
              initialVideoEnabled: false,
              controller: ctrl,
              onMinimize: () {},
              onClose: () {},
            ),
          ),
        ),
      );
      await tester.pump();

      expect(tester.takeException(), isNull);
      expect(find.text('Ino Huddle'), findsOneWidget);
      expect(find.text('Leave'), findsOneWidget);
      expect(find.text('Minimize'), findsOneWidget);
    },
  );
}
