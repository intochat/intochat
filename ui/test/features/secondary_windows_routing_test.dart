import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

void main() {
  testWidgets(
    'FloatingCompanionScreen supports all 10 mascots and 5 desktop states with zero overflow',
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

      expect(FloatingCompanionScreen.allMascots.length, 10);
      expect(find.text('Ino · Ready'), findsOneWidget);
      expect(tester.takeException(), isNull);

      for (final state in CompanionDesktopState.values) {
        await tester.pumpWidget(
          IcRootApp(
            themeOverride: IcThemeData.obsidianInk(),
            home: FloatingCompanionScreen(
              initialMascot: 'ember',
              initialDesktopState: state,
              activeToolLabel: 'Analyzing Book1.xlsx',
              voiceCaption: 'Schedule 14:00 sync',
            ),
          ),
        );
        await tester.pump();
        expect(tester.takeException(), isNull);
      }
    },
  );

  testWidgets(
    'StandaloneConsoleScreen renders Command Center and defaults no-match to Ask Assistant',
    (tester) async {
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

      expect(find.text('Command Center'), findsOneWidget);
      expect(find.text('Ctrl + /'), findsOneWidget);

      await tester.tap(find.text('Open Settings'));
      await tester.pump();
      expect(submitted, '/open settings');

      await tester.enterText(
        find.byType(EditableText),
        'summarize Q4 margin variance',
      );
      await tester.pump();

      expect(
        find.text('Ask Assistant: "summarize Q4 margin variance"'),
        findsOneWidget,
      );
      expect(find.textContaining('Ask Ino'), findsNothing);

      await tester.tap(
        find.text('Ask Assistant: "summarize Q4 margin variance"'),
      );
      await tester.pump();
      expect(submitted, 'summarize Q4 margin variance');
    },
  );
}
