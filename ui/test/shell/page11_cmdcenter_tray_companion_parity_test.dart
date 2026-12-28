import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/shell/floating_companion_screen.dart';
import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';
import 'package:intochat_os_flutter_shell/shell/standalone_console_screen.dart';
import 'package:intochat_os_flutter_shell/shell/tray_flyout_screen.dart';
import 'package:intochat_os_flutter_shell/theme.dart';

void main() {
  testWidgets(
    'Page 11 Command Center, TrayFlyoutScreen & FloatingCompanionScreen render in WarmPaper & WarmInk with 0 overflow',
    (tester) async {
      for (final theme in [
        IcThemeData.warmPaper(),
        IcThemeData.obsidianInk(),
      ]) {
        tester.view.physicalSize = const Size(820, 620);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.resetPhysicalSize);

        String? launched;
        await tester.pumpWidget(
          IcRootApp(
            themeOverride: theme,
            home: TrayFlyoutScreen(
              onLaunchApp: (cmd) => launched = cmd,
              onOpenSettings: () {},
              onQuit: () {},
              onDismiss: () {},
            ),
          ),
        );
        await tester.pump();
        expect(find.text('IntoChat OS'), findsOneWidget);
        expect(find.text('IntoChat Auto'), findsOneWidget);
        await tester.tap(find.text('Notes'));
        await tester.pump();
        expect(launched, '/open notes');
        expect(tester.takeException(), isNull);

        await tester.pumpWidget(
          IcRootApp(
            themeOverride: theme,
            home: StandaloneConsoleScreen(onSubmit: (_) {}, onDismiss: () {}),
          ),
        );
        await tester.pump();
        expect(find.text('AutoFocus [0]'), findsOneWidget);
        expect(find.text('OS APPS'), findsOneWidget);
        expect(tester.takeException(), isNull);

        await tester.pumpWidget(
          IcRootApp(
            themeOverride: theme,
            home: const FloatingCompanionScreen(
              initialMascot: 'ino',
              initialMood: 'listening',
              initialDesktopState: CompanionDesktopState.voiceCaption,
              voiceCaption: 'Syncing v8.1 tokens',
            ),
          ),
        );
        await tester.pump();
        expect(tester.takeException(), isNull);
      }
    },
  );
}
