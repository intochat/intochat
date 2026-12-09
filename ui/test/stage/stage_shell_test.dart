import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/stage/stage_shell.dart';

Widget _wrap(Widget child, Size size) {
  return MaterialApp(theme: UiThemeSeeds.warmPaper.toThemeData(), home: child);
}

void main() {
  testWidgets('StageShell composes chat, canvas, run and diff at 1440x900', (
    tester,
  ) async {
    await tester.binding.setSurfaceSize(const Size(1440, 900));
    addTearDown(() => tester.binding.setSurfaceSize(null));

    await tester.pumpWidget(_wrap(const StageShell(), const Size(1440, 900)));
    await tester.pump();

    expect(find.text('Cloud architecture review'), findsOneWidget);
    expect(find.text('Architecture'), findsOneWidget);
    expect(find.textContaining('Ino suggests'), findsOneWidget);
    expect(find.text('Apply'), findsOneWidget);
    expect(find.text('Run'), findsOneWidget);
    expect(find.text('Tree'), findsOneWidget);
    expect(find.text('Diff'), findsOneWidget);
    expect(find.text('Ino + Maya'), findsOneWidget);

    await tester.tap(find.text('Apply'));
    await tester.pump();
    expect(find.text('Queue'), findsOneWidget);
    expect(tester.takeException(), isNull);
  });

  testWidgets(
    'StageShell keeps one primary surface and a composer at 390x844',
    (tester) async {
      await tester.binding.setSurfaceSize(const Size(390, 844));
      addTearDown(() => tester.binding.setSurfaceSize(null));

      await tester.pumpWidget(_wrap(const StageShell(), const Size(390, 844)));
      await tester.pump();

      expect(find.text('Canvas'), findsOneWidget);
      expect(find.text('Chat'), findsOneWidget);
      expect(find.text('Run'), findsWidgets);
      expect(find.textContaining('Ino suggests'), findsOneWidget);

      await tester.tap(find.text('Chat'));
      await tester.pump();
      expect(find.text('Ino + Maya'), findsOneWidget);
      expect(find.textContaining('Ask Ino or reply'), findsOneWidget);
      expect(tester.takeException(), isNull);
    },
  );
}
