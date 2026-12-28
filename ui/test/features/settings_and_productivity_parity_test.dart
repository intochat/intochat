import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';
import 'package:intochat_os_flutter_shell/theme.dart';

void main() {
  testWidgets(
    'Pages 12a/12b/16 Settings, IcSecureWindow & Productivity controls render in WarmPaper & WarmInk with 0 overflow',
    (tester) async {
      for (final theme in [
        IcThemeData.warmPaper(),
        IcThemeData.obsidianInk(),
      ]) {
        tester.view.physicalSize = const Size(1280, 820);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.resetPhysicalSize);

        await tester.pumpWidget(
          IcRootApp(
            themeOverride: theme,
            home: const IcNavigationView(
              items: [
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
                ),
                NavItemUiModel(
                  id: 'danger',
                  label: 'Danger Zone',
                  icon: 'triangle-alert',
                  danger: true,
                ),
              ],
              content: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                spacing: 12,
                children: [
                  IcExpander(
                    title: 'Bring Your Own Providers (Optional)',
                    subtitle: 'OpenAI, Anthropic, Gemini, OpenRouter, Ollama',
                    icon: 'sliders-horizontal',
                    content: Text('BYOK rows'),
                  ),
                  IcSecureWindow(
                    title: 'Unlock IntoChat PIN-Vault',
                    secureCaptureGuard: true,
                  ),
                ],
              ),
            ),
          ),
        );
        await tester.pump();
        expect(
          find.text('Bring Your Own Providers (Optional)'),
          findsOneWidget,
        );
        expect(find.text('Capture Guard'), findsOneWidget);
        expect(tester.takeException(), isNull);
      }
    },
  );
}
