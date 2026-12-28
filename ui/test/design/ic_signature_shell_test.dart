import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/controls/models/ui_models.dart';
import 'package:intochat_os_flutter_shell/controls/navigation/ic_mobile_pill_dock.dart';
import 'package:intochat_os_flutter_shell/controls/navigation/ic_navigation_view.dart';
import 'package:intochat_os_flutter_shell/shell/floating_companion_screen.dart';
import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';
import 'package:intochat_os_flutter_shell/shell/standalone_console_screen.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

void main() {
  const navItems = [
    NavItemUiModel(
      id: 'general',
      label: 'General',
      icon: 'settings',
      selected: false,
    ),
    NavItemUiModel(
      id: 'ai',
      label: 'AI & Providers',
      icon: 'sparkles',
      selected: true,
    ),
    NavItemUiModel(
      id: 'vault',
      label: 'API Keys & Vault',
      icon: 'key-round',
      selected: false,
    ),
    NavItemUiModel(
      id: 'danger',
      label: 'Danger Zone',
      icon: 'triangle-alert',
      danger: true,
    ),
  ];

  testWidgets(
    'IcNavigationView renders desktop Frosted Vellum shell and mobile Pill Dock with zero overflow',
    (tester) async {
      for (final theme in [
        IcThemeData.warmPaper(),
        IcThemeData.obsidianInk(),
      ]) {
        // Desktop 1280x820
        tester.view.physicalSize = const Size(1280, 820);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.resetPhysicalSize);

        await tester.pumpWidget(
          IcRootApp(
            themeOverride: theme,
            home: IcNavigationView(
              items: navItems,
              content: const Text('Settings Sheet'),
              onSelectItem: (_) {},
            ),
          ),
        );
        await tester.pump();
        expect(find.text('AI & Providers'), findsOneWidget);
        expect(find.text('Danger Zone'), findsOneWidget);
        expect(find.byType(IcMobilePillDock), findsNothing);
        expect(tester.takeException(), isNull);

        // Mobile 393x800
        tester.view.physicalSize = const Size(393, 800);
        await tester.pumpWidget(
          IcRootApp(
            themeOverride: theme,
            home: IcNavigationView(
              items: navItems,
              content: const Text('Mobile Sheet'),
              onSelectItem: (_) {},
            ),
          ),
        );
        await tester.pump();
        expect(find.byType(IcMobilePillDock), findsOneWidget);
        expect(find.text('Mobile Sheet'), findsOneWidget);
        expect(tester.takeException(), isNull);
      }
    },
  );

  testWidgets(
    'StandaloneConsoleScreen renders AutoFocus [0] and OS APPS grid',
    (tester) async {
      tester.view.physicalSize = const Size(900, 680);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);

      await tester.pumpWidget(
        IcRootApp(
          themeOverride: IcThemeData.obsidianInk(),
          home: StandaloneConsoleScreen(onSubmit: (_) {}, onDismiss: () {}),
        ),
      );
      await tester.pump();
      expect(find.text('AutoFocus [0]'), findsOneWidget);
      expect(find.text('OS APPS'), findsOneWidget);
      expect(tester.takeException(), isNull);
    },
  );

  testWidgets('FloatingCompanionScreen renders all desktop states cleanly', (
    tester,
  ) async {
    for (final state in CompanionDesktopState.values) {
      await tester.pumpWidget(
        IcRootApp(
          themeOverride: IcThemeData.obsidianInk(),
          home: FloatingCompanionScreen(
            initialMascot: 'ino',
            initialMood: 'listening',
            initialDesktopState: state,
          ),
        ),
      );
      await tester.pump();
      expect(tester.takeException(), isNull);
    }
  });
}
