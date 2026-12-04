import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

import 'package:intochat_os_flutter_shell/src/calls/call_overlay_shell.dart';

void main() {
  test('CallOverlayController transitions between hidden, expanded, and minimizedPip', () {
    final controller = CallOverlayController();
    expect(controller.presentation, CallPresentation.hidden);
    expect(controller.isActive, isFalse);

    controller.showExpanded(title: 'Ino Huddle', micEnabled: true, cameraEnabled: false);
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

  testWidgets('MinimizedCallPill renders title and triggers expand, mute, and hangup', (tester) async {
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
  });
}
