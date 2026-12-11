import 'dart:io';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

void main() {
  group('DoubleRef negative-sentinel & non-negative padding architecture guard', () {
    test(
      'ui/lib never performs arithmetic or comparisons directly on MixToken<double>() DoubleRef sentinels',
      () {
        final libDir = Directory('lib');
        final dartFiles = libDir
            .listSync(recursive: true)
            .whereType<File>()
            .where((f) => f.path.endsWith('.dart'));

        // Mix 2.5's `MixToken<double>.call()` returns an erased negative float
        // sentinel (`-0.000001`). Any `+`, `-`, `*`, `/`, or `.clamp(` on it
        // corrupts the sentinel and produces negative padding/sizes.
        final forbiddenPattern = RegExp(
          r'UiMixTokens\.(spaceSmall|spaceMedium|spaceLarge)\(\)\s*([+\-*/%]|\.clamp\()',
        );

        final violations = <String>[];
        for (final f in dartFiles) {
          final lines = f.readAsLinesSync();
          for (var i = 0; i < lines.length; i++) {
            if (forbiddenPattern.hasMatch(lines[i])) {
              violations.add('${f.path}:${i + 1}: ${lines[i].trim()}');
            }
          }
        }

        expect(
          violations,
          isEmpty,
          reason:
              'Never perform arithmetic on UiMixTokens.<doubleToken>() DoubleRef sentinels; use .resolve(context) instead:\n${violations.join('\n')}',
        );
      },
    );

    testWidgets(
      'UiMixButton renders structured C# OsMixStyles (regular, compact, FilterPill, negative-clamped wire) across presets & compact density without ErrorWidget',
      (tester) async {
        for (final seeds in [
          UiThemeSeeds.warmPaper,
          UiThemeSeeds.compactPro,
          UiThemeSeeds.forPreset(
            IcStylePreset.fluentAcrylic,
            brightness: Brightness.dark,
            density: UiDensity.compact,
          ),
        ]) {
          await tester.pumpWidget(
            MaterialApp(
              theme: seeds.toThemeData(),
              builder: (context, child) => UiSeedThemeScope(
                seeds: seeds,
                wrapTheme: false,
                child: child!,
              ),
              home: Scaffold(
                body: Center(
                  child: Wrap(
                    spacing: 8,
                    runSpacing: 8,
                    children: [
                      UiMixButton(
                        label: 'Primary Regular',
                        icon: 'sparkles',
                        style: UiStyleData.fromWire(const {
                          'tone': 'accent',
                          'typography': 'label',
                          'elevation': 'flat',
                          'motion': 'snappy',
                          'hover': {'tone': 'accentstrong'},
                        }),
                        onPressed: () {},
                      ),
                      UiMixButton(
                        label: 'Ghost Compact',
                        icon: 'sliders-horizontal',
                        compact: true,
                        style: UiStyleData.fromWire(const {
                          'tone': 'ghost',
                          'typography': 'label',
                          'motion': 'snappy',
                          'hover': {'tone': 'subtle'},
                        }),
                        onPressed: () {},
                      ),
                      UiMixButton(
                        label: 'Selected Pill',
                        compact: true,
                        style: UiStyleData.fromWire(const {
                          'tone': 'accenttint',
                          'typography': 'label',
                          'hover': {'tone': 'accent'},
                        }),
                        onPressed: () {},
                      ),
                      UiMixButton(
                        label: 'Malformed Negative Wire Padding',
                        compact: true,
                        style: UiStyleData.fromWire(const {
                          'tone': 'secondary',
                          'paddingX': -12,
                          'paddingY': -8,
                          'radius': -4,
                        }),
                        onPressed: () {},
                      ),
                    ],
                  ),
                ),
              ),
            ),
          );
          await tester.pump();
          expect(tester.takeException(), isNull);
          expect(find.byType(ErrorWidget), findsNothing);
        }
      },
    );
  });
}
