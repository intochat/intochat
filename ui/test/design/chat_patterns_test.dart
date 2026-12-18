import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/src/design/patterns/patterns.dart';
import 'package:intochat_os_flutter_shell/src/theme/mix/ui_theme.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

Widget _wrapDark(Widget child) => MaterialApp(
  theme: UiTheme.dark('warm-paper'),
  home: Scaffold(body: Center(child: child)),
);

void main() {
  testWidgets('UiAttachmentChip.fromKind renders label and fires onRemove', (
    tester,
  ) async {
    var removed = false;
    await tester.pumpWidget(
      _wrapDark(
        UiAttachmentChip.fromKind(
          key: const ValueKey('chip-1'),
          kind: 'image',
          fileName: 'diagram.png',
          onRemove: () => removed = true,
        ),
      ),
    );

    expect(find.byKey(const ValueKey('chip-1')), findsOneWidget);
    expect(find.text('diagram.png'), findsOneWidget);
    expect(find.byIcon(LucideIcons.image), findsOneWidget);

    await tester.tap(find.byIcon(LucideIcons.x));
    await tester.pump();
    expect(removed, isTrue);
  });

  testWidgets('UiComposerSubmitButton handles send and stop states', (
    tester,
  ) async {
    var sent = false;
    var stopped = false;

    await tester.pumpWidget(
      _wrapDark(
        UiComposerSubmitButton(
          enabled: true,
          busy: false,
          onSend: () => sent = true,
          onStop: () => stopped = true,
        ),
      ),
    );
    await tester.tap(find.byType(UiComposerSubmitButton));
    await tester.pump();
    expect(sent, isTrue);
    expect(stopped, isFalse);

    await tester.pumpWidget(
      _wrapDark(
        UiComposerSubmitButton(
          enabled: true,
          busy: true,
          onSend: () => sent = true,
          onStop: () => stopped = true,
        ),
      ),
    );
    expect(find.byIcon(LucideIcons.square), findsOneWidget);
    await tester.tap(find.byType(UiComposerSubmitButton));
    await tester.pump();
    expect(stopped, isTrue);
  });

  testWidgets(
    'UiComposerDockSurface and timeline helpers render in dark mode',
    (tester) async {
      await tester.pumpWidget(
        _wrapDark(
          const Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              UiSystemNoticePill(text: 'Encrypted thread'),
              UiThinkingBubble(),
              UiTypingIndicator(names: ['Ino']),
              UiInlineErrorBanner(message: 'Connection reset'),
              UiComposerDockSurface(
                contentKey: 'dock',
                child: Text('Composer'),
              ),
            ],
          ),
        ),
      );

      expect(find.text('Encrypted thread'), findsOneWidget);
      expect(find.text('Ino is thinking…'), findsOneWidget);
      expect(find.text('Ino typing…'), findsOneWidget);
      expect(find.text('Connection reset'), findsOneWidget);
      expect(find.text('Composer'), findsOneWidget);
    },
  );
}
