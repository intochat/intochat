import 'dart:io';

import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

void main() {
  test('ui/lib enforces design-system guardrails (no hardcoded radii, raw fonts, static palette pins, Material bypasses, or color-only status dots)', () {
    final violations = <String>[];

    final rawFontPattern = RegExp(
      r'''fontFamily\s*:\s*['"](?:SF Pro Text|monospace)['"]''',
    );
    final staticPinPattern = RegExp(
      r'\b(?:IcSemantic\w*|UiColors\.linearCarbonDark)\b',
    );
    final rawRadiusPattern = RegExp(r'\bBorderRadius\.circular\(\s*\d');
    final materialImportPattern = RegExp(
      r'''^\s*import\s+['"]package:flutter/(?:material|cupertino)\.dart['"]''',
      multiLine: true,
    );
    final statusDotFiles = const {
      'lib/controls/display/ic_status_pill.dart',
      'lib/controls/feedback/ic_banner.dart',
      'lib/controls/feedback/ic_toast.dart',
      'lib/shell/floating_companion_screen.dart',
    };

    for (final entity in Directory('lib').listSync(recursive: true)) {
      if (entity is! File || !entity.path.endsWith('.dart')) continue;
      final norm = entity.path.replaceAll('\\', '/');
      if (norm.contains('/wire/generated/') || norm.endsWith('.g.dart')) {
        continue;
      }

      final text = entity.readAsStringSync();

      if (rawFontPattern.hasMatch(text)) {
        violations.add(
          '$norm hardcodes forbidden fontFamily (SF Pro Text / monospace)',
        );
      }
      if (materialImportPattern.hasMatch(text)) {
        violations.add('$norm imports Material/Cupertino directly');
      }
      if (!norm.startsWith('lib/theme/')) {
        if (staticPinPattern.hasMatch(text)) {
          violations.add(
            '$norm pins static IcSemantic/UiColors palette outside lib/theme/',
          );
        }
        if (rawRadiusPattern.hasMatch(text)) {
          violations.add(
            '$norm uses raw numeric BorderRadius.circular(...) instead of t.radii.*',
          );
        }
      }
      if (statusDotFiles.contains(norm) && text.contains('BoxShape.circle')) {
        violations.add(
          '$norm renders a bare color-only BoxShape.circle status dot',
        );
      }
    }

    expect(violations, isEmpty, reason: violations.join('\n'));
  });

  for (final (modeName, theme) in [
    ('WarmPaper Light', IcThemeData.warmPaper()),
    ('WarmInk Dark', IcThemeData.obsidianInk()),
  ]) {
    testWidgets(
      'IcStatusPill, IcBanner, and IcToast render icon-paired status cues in $modeName',
      (tester) async {
        await tester.pumpWidget(
          Directionality(
            textDirection: TextDirection.ltr,
            child: IcTheme(
              data: theme,
              child: Column(
                mainAxisSize: MainAxisSize.min,
                children: [
                  for (final tone in IcStatusTone.values)
                    IcStatusPill(label: 'Status ${tone.name}', tone: tone),
                  const IcBanner(
                    title: 'Sync paused',
                    message: 'Reconnect to resume.',
                    tone: IcStatusTone.thinking,
                  ),
                  const IcToast(
                    message: 'Settings saved.',
                    tone: IcStatusTone.done,
                    progress: 0.5,
                  ),
                ],
              ),
            ),
          ),
        );

        // 5 status pills + 1 banner + 1 toast = 7 explicit IcIcon status cues
        expect(find.byType(IcIcon), findsNWidgets(7));
        expect(find.text('Status done'), findsOneWidget);
        expect(find.text('Sync paused'), findsOneWidget);
        expect(find.text('Settings saved.'), findsOneWidget);
      },
    );
  }
}
