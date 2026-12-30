import 'dart:io';

import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

void main() {
  test('ui/lib enforces design-system guardrails (no hardcoded radii, raw fonts, static palette pins, or color-only status dots)', () {
    final violations = <String>[];

    final rawFontPattern = RegExp(
      r'''fontFamily\s*:\s*['"](?:SF Pro Text|monospace)['"]''',
    );
    final staticPinPattern = RegExp(
      r'\b(?:IcSemantic\w*|UiColors\.linearCarbonDark)\b',
    );
    final rawRadiusPattern = RegExp(r'\b(?:Border)?Radius\.circular\(\s*\d');
    const statusDotDirectories = [
      'lib/controls/display/',
      'lib/controls/feedback/',
      'lib/shell/',
    ];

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
      if (!norm.startsWith('lib/theme/')) {
        if (staticPinPattern.hasMatch(text)) {
          violations.add(
            '$norm pins static IcSemantic/UiColors palette outside lib/theme/',
          );
        }
        if (rawRadiusPattern.hasMatch(text)) {
          violations.add(
            '$norm uses raw numeric (Border)?Radius.circular(...) instead of t.radii.*',
          );
        }
      }
      if (statusDotDirectories.any(norm.startsWith) &&
          text.contains('BoxShape.circle')) {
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
      'IcStatusPill, IcInfoBadge, IcBanner, and IcToast render icon-paired status cues in $modeName',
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
                  const IcInfoBadge(tone: IcStatusTone.accent),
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

        // 5 status pills + 1 info badge + 1 banner + 1 toast = 8 explicit IcIcon status cues
        expect(find.byType(IcIcon), findsNWidgets(8));
        expect(find.text('Status done'), findsOneWidget);
        expect(find.text('Sync paused'), findsOneWidget);
        expect(find.text('Settings saved.'), findsOneWidget);
      },
    );
  }
}
