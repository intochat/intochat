import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/desktop/launcher/command_palette.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/workspace/known_apps.dart';

void main() {
  group('VibeOS Bench — App Registration', () {
    test(
      'figcraft is registered in compiledOsAppIds and craftStudioAppIds',
      () {
        expect(compiledOsAppIds, contains('figcraft'));
        expect(craftStudioAppIds, contains('figcraft'));
      },
    );
  });

  group('VibeOS Bench — Responsive Breakpoints (480 / 834 / 1440px)', () {
    for (final width in const [480.0, 834.0, 1440.0]) {
      testWidgets(
        'CommandPalette Console renders with 0 overflows and 0 neuron:// URIs at ${width.toInt()}px',
        (tester) async {
          tester.view.physicalSize = Size(width, 900);
          tester.view.devicePixelRatio = 1.0;
          addTearDown(tester.view.resetPhysicalSize);
          addTearDown(tester.view.resetDevicePixelRatio);

          await tester.pumpWidget(
            MaterialApp(
              home: UiSeedThemeScope(
                seeds: UiThemeSeeds.warmPaper,
                child: Scaffold(
                  body: CommandPalette(onClose: () {}, onLaunchApp: (_) {}),
                ),
              ),
            ),
          );
          await tester.pumpAndSettle();

          expect(tester.takeException(), isNull);
          expect(find.textContaining('neuron://'), findsNothing);
        },
      );
    }
  });
}
