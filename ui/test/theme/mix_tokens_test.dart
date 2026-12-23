import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

void main() {
  group('WCAG contrast calculation', () {
    test('black on white is 21:1 and AAA', () {
      final ratio = contrastRatio(Colors.black, Colors.white);
      expect(ratio, closeTo(21.0, 0.01));
      expect(wcagContrastGrade(ratio), 'AAA');
    });

    test('identical colors have 1:1 contrast and Fail', () {
      final ratio = contrastRatio(
        const Color(0xFF1F5EFF),
        const Color(0xFF1F5EFF),
      );
      expect(ratio, closeTo(1.0, 0.01));
      expect(wcagContrastGrade(ratio), 'Fail');
    });

    test(
      'deriveOnAccent picks dark ink for bright accents and white for dark',
      () {
        expect(
          deriveOnAccent(const Color(0xFF0078D4)),
          const Color(0xFFFFFFFF),
        );
        expect(
          deriveOnAccent(const Color(0xFFFACC15)),
          const Color(0xFF17140F),
        );
      },
    );
  });

  group('UiThemeSeeds derivation', () {
    test('named presets have expected brightness and readable onAccent', () {
      for (final preset in UiThemeSeeds.presets) {
        final s = preset.seeds;
        expect(s.accentContrastRatio, greaterThanOrEqualTo(3.0));
        final colors = s.toUiColors();
        expect(colors.accent, s.accent);
        expect(colors.onAccent, s.onAccent);
        expect(colors.brightness, s.brightness);
      }
    });

    test('density scales spacing and control heights', () {
      final compact = UiThemeSeeds.warmPaper
          .copyWith(density: UiDensity.compact)
          .toUiTokens();
      final comfortable = UiThemeSeeds.warmPaper
          .copyWith(density: UiDensity.comfortable)
          .toUiTokens();
      final spacious = UiThemeSeeds.warmPaper
          .copyWith(density: UiDensity.spacious)
          .toUiTokens();

      expect(compact.spaceMedium, lessThan(comfortable.spaceMedium));
      expect(spacious.spaceMedium, greaterThan(comfortable.spaceMedium));
      expect(compact.buttonHeight, lessThan(comfortable.buttonHeight));
      expect(spacious.buttonHeight, greaterThan(comfortable.buttonHeight));
    });

    test('radiusScale scales control and card radii', () {
      final sharp = UiThemeSeeds.warmPaper
          .copyWith(radiusScale: UiRadiusScale.sharp)
          .toUiTokens();
      final fluent = UiThemeSeeds.warmPaper
          .copyWith(radiusScale: UiRadiusScale.fluent)
          .toUiTokens();
      final pill = UiThemeSeeds.warmPaper
          .copyWith(radiusScale: UiRadiusScale.pill)
          .toUiTokens();

      expect(sharp.controlRadius, lessThan(fluent.controlRadius));
      expect(pill.controlRadius, greaterThan(fluent.controlRadius));
      expect(sharp.card, lessThan(fluent.card));
      expect(pill.card, greaterThan(fluent.card));
    });

    test('reduced motion zeroes animation durations', () {
      final reduced = UiThemeSeeds.warmPaper
          .copyWith(motion: UiMotionMode.reduced)
          .toUiTokens();
      expect(reduced.fast, Duration.zero);
      expect(reduced.base, Duration.zero);
      expect(reduced.slow, Duration.zero);
    });

    testWidgets(
      'UiSeedThemeScope provides UiColors and UiTokens via ThemeData',
      (tester) async {
        Color? resolvedUiAccent;
        double? resolvedUiSpace;
        final seeds = UiThemeSeeds.warmDark.copyWith(
          density: UiDensity.compact,
        );

        await tester.pumpWidget(
          MaterialApp(
            home: UiSeedThemeScope(
              seeds: seeds,
              child: Builder(
                builder: (context) {
                  resolvedUiAccent = UiColors.of(context).accent;
                  resolvedUiSpace = UiTokens.of(context).spaceMedium;
                  return const SizedBox.shrink();
                },
              ),
            ),
          ),
        );

        expect(resolvedUiAccent, seeds.accent);
        expect(resolvedUiSpace, seeds.toUiTokens().spaceMedium);
      },
    );

    test('morphing custom accent preserves Warm Paper surfaces', () {
      for (final brightness in Brightness.values) {
        final dark = brightness == Brightness.dark;
        final canonical = dark
            ? UiColors.warmPaperDark
            : UiColors.warmPaperLight;
        final seeds = UiThemeSeeds.forPreset(
          IcStylePreset.warmPaper,
          brightness: brightness,
        );
        expect(seeds.toUiColors(), canonical);

        const customAccent = Color(0xFFEA580C);
        final morphed = seeds.copyWith(accent: customAccent).toUiColors();
        expect(morphed.accent, customAccent);
        expect(morphed.surfacePage, canonical.surfacePage);
      }
    });
  });
}
