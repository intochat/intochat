import 'dart:math' as math;
import 'dart:ui';

import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette_presets.dart';

/// Alpha-composites [fg] over an opaque [bg] using standard Porter-Duff src-over.
Color _compositeOver(Color fg, Color bg) {
  final fa = fg.a;
  final r = fg.r * fa + bg.r * (1.0 - fa);
  final g = fg.g * fa + bg.g * (1.0 - fa);
  final b = fg.b * fa + bg.b * (1.0 - fa);
  return Color.from(alpha: 1.0, red: r, green: g, blue: b);
}

double _linearize(double channel) => channel <= 0.03928
    ? channel / 12.92
    : math.pow((channel + 0.055) / 1.055, 2.4).toDouble();

double _relativeLuminance(Color c) =>
    0.2126 * _linearize(c.r) +
    0.7152 * _linearize(c.g) +
    0.0722 * _linearize(c.b);

double _contrastRatio(Color fg, Color bg) {
  final l1 = _relativeLuminance(fg);
  final l2 = _relativeLuminance(bg);
  final hi = math.max(l1, l2);
  final lo = math.min(l1, l2);
  return (hi + 0.05) / (lo + 0.05);
}

void main() {
  const palettes = <String, (IcPalette, Brightness)>{
    'warmPaper': (IcPalette.warmPaper, Brightness.light),
    'obsidianInk': (IcPalette.obsidianInk, Brightness.dark),
    'nordicSlateDark': (IcPalettePresets.nordicSlateDark, Brightness.dark),
    'nordicSlateLight': (IcPalettePresets.nordicSlateLight, Brightness.light),
    'forestMossDark': (IcPalettePresets.forestMossDark, Brightness.dark),
    'forestMossLight': (IcPalettePresets.forestMossLight, Brightness.light),
    'terracottaLight': (IcPalettePresets.terracottaLight, Brightness.light),
    'terracottaDark': (IcPalettePresets.terracottaDark, Brightness.dark),
    'amethystDark': (IcPalettePresets.amethystDark, Brightness.dark),
    'amethystLight': (IcPalettePresets.amethystLight, Brightness.light),
    'monochromeLight': (IcPalettePresets.monochromeLight, Brightness.light),
    'monochromeDark': (IcPalettePresets.monochromeDark, Brightness.dark),
  };

  group('WCAG 2.2 AA IcPalette contrast', () {
    for (final entry in palettes.entries) {
      final name = entry.key;
      final (palette, brightness) = entry.value;
      final backdrop = brightness == Brightness.dark
          ? const Color(0xFF000000)
          : const Color(0xFFFFFFFF);

      test(
        '$name meets SC 1.4.3 (>= 4.5:1) for text, buttons, and status badges',
        () {
          final canvas = _compositeOver(palette.canvas, backdrop);
          final surface = _compositeOver(palette.surface, canvas);
          final recessed = _compositeOver(palette.recessed, canvas);
          final elevated = _compositeOver(palette.surfaceElevated, canvas);

          final surfaces = <String, Color>{
            'canvas': canvas,
            'surface': surface,
            'recessed': recessed,
            'surfaceElevated': elevated,
          };

          final textTokens = <String, Color>{
            'ink': palette.ink,
            'inkSecondary': palette.inkSecondary,
            'inkMuted': palette.inkMuted,
            'inkSubtle': palette.inkSubtle,
          };

          for (final textEntry in textTokens.entries) {
            for (final surfEntry in surfaces.entries) {
              final fg = _compositeOver(textEntry.value, surfEntry.value);
              final ratio = _contrastRatio(fg, surfEntry.value);
              expect(
                ratio,
                greaterThanOrEqualTo(4.5),
                reason:
                    '$name: ${textEntry.key} on ${surfEntry.key} contrast is '
                    '${ratio.toStringAsFixed(2)}:1 (expected >= 4.5:1)',
              );
            }
          }

          final accentBg = _compositeOver(palette.accent, surface);
          final onAccentFg = _compositeOver(palette.onAccent, accentBg);
          final accentRatio = _contrastRatio(onAccentFg, accentBg);
          expect(
            accentRatio,
            greaterThanOrEqualTo(4.5),
            reason:
                '$name: onAccent on accent contrast is '
                '${accentRatio.toStringAsFixed(2)}:1 (expected >= 4.5:1)',
          );

          final statusPairs = <(String, Color, Color)>[
            ('done/doneSoft', palette.done, palette.doneSoft),
            ('thinking/thinkingSoft', palette.thinking, palette.thinkingSoft),
            ('fault/faultSoft', palette.fault, palette.faultSoft),
          ];

          for (final (label, fgRaw, bgRaw) in statusPairs) {
            final bg = _compositeOver(bgRaw, surface);
            final fg = _compositeOver(fgRaw, bg);
            final ratio = _contrastRatio(fg, bg);
            expect(
              ratio,
              greaterThanOrEqualTo(4.5),
              reason:
                  '$name: $label contrast is '
                  '${ratio.toStringAsFixed(2)}:1 (expected >= 4.5:1)',
            );
          }
        },
      );

      test(
        '$name meets SC 1.4.11 (>= 3.0:1) for borderStrong on surface and recessed',
        () {
          final canvas = _compositeOver(palette.canvas, backdrop);
          final surface = _compositeOver(palette.surface, canvas);
          final recessed = _compositeOver(palette.recessed, canvas);

          for (final surfEntry in <String, Color>{
            'surface': surface,
            'recessed': recessed,
          }.entries) {
            final border = _compositeOver(
              palette.borderStrong,
              surfEntry.value,
            );
            final ratio = _contrastRatio(border, surfEntry.value);
            expect(
              ratio,
              greaterThanOrEqualTo(3.0),
              reason:
                  '$name: borderStrong on ${surfEntry.key} contrast is '
                  '${ratio.toStringAsFixed(2)}:1 (expected >= 3.0:1)',
            );
          }
        },
      );
    }
  });
}
