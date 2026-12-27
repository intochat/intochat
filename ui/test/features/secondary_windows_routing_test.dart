import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

void main() {
  testWidgets(
    'FloatingCompanionScreen renders inside 148x164 with zero overflow',
    (tester) async {
      await tester.binding.setSurfaceSize(const Size(148, 164));
      addTearDown(() => tester.binding.setSurfaceSize(null));

      await tester.pumpWidget(
        IcRootApp(
          themeOverride: IcThemeData.obsidianInk(),
          home: const FloatingCompanionScreen(),
        ),
      );
      await tester.pump();

      expect(find.text('Ino · Ready'), findsOneWidget);
      expect(tester.takeException(), isNull);
    },
  );

  testWidgets('StandaloneConsoleScreen renders console and submits command', (
    tester,
  ) async {
    String? submitted;
    await tester.pumpWidget(
      IcRootApp(
        themeOverride: IcThemeData.warmPaper(),
        home: StandaloneConsoleScreen(
          onSubmit: (v) => submitted = v,
          onDismiss: () {},
        ),
      ),
    );
    await tester.pump();

    expect(find.text('IntoChat Console'), findsOneWidget);
    await tester.tap(find.text('Open Settings'));
    await tester.pump();
    expect(submitted, '/open settings');
  });
}
