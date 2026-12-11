import 'dart:convert';
import 'dart:io';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

PublishedViewPayload _published(Map<String, dynamic> viewJson) =>
    PublishedViewPayload.fromJson({'generation': 1, 'view': viewJson});

PublishedViewPayload _fallbackChildView(String name) =>
    PublishedViewPayload.fromJson({
      'generation': 1,
      'view': {
        'title': name,
        'root': {'kind': 'text', 'value': ''},
      },
    });

void main() {
  final file = File('test/scenarios/shipped_app_views.json');
  final rawList = (jsonDecode(file.readAsStringSync()) as List)
      .cast<Map<String, dynamic>>();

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
        // corrupts the sentinel and produces negative padding/sizes!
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

  group('Real C#-exported shipped OS app views render with zero ErrorWidgets', () {
    test('shipped_app_views.json covers all flagship OS apps and Settings sections', () {
      final ids = rawList.map((e) => e['id'] as String).toSet();
      expect(
        ids,
        containsAll(<String>[
          'creative-studio:hub',
          'creative-studio:wasm:photocraft',
          'creative-studio:mcp:photocraft',
          'settings:general',
          'settings:desktop',
          'settings:models',
          'settings:danger',
          'usage:default',
          'usage:with-spend',
          'marketplace:default',
          'creator:skills',
          'creator:brain',
          'gallery:control.button',
          'gallery:searchBox',
          'tasks:board',
          'data-studio:default',
          'markdraw:default',
          'devui:default',
          'engineer:default',
          'aspire:default',
        ]),
      );
    });

    for (final entry in rawList) {
      final id = entry['id'] as String;
      final viewMap = Map<String, dynamic>.from(entry['view'] as Map);

      testWidgets('shipped C# OS view renders cleanly on desktop & compact: $id', (
        tester,
      ) async {
        final seeds = UiThemeSeeds.forPreset(
          IcStylePreset.fluentAcrylic,
          brightness: Brightness.dark,
        );

        for (final surfaceSize in const [Size(1440, 900), Size(390, 844)]) {
          tester.view.physicalSize = surfaceSize;
          tester.view.devicePixelRatio = 1.0;
          addTearDown(tester.view.resetPhysicalSize);
          addTearDown(tester.view.resetDevicePixelRatio);

          await tester.pumpWidget(
            MaterialApp(
              theme: seeds.toThemeData(),
              builder: (context, child) => UiSeedThemeScope(
                seeds: seeds,
                wrapTheme: false,
                child: child!,
              ),
              home: Scaffold(
                body: ViewHost(
                  kind: 'view',
                  name: 'local/apps/$id/view',
                  overrides: ViewHostOverrides(
                    knowsApp: (_) => true,
                    load: (kind, name) async {
                      if (kind == 'viewport') return const ViewportPayload();
                      if (name == 'local/apps/$id/view') {
                        return _published(viewMap);
                      }
                      return _fallbackChildView(name);
                    },
                    watch: (_, _) => const Stream.empty(),
                    onAction: (_) async => {'delivered': true},
                  ),
                ),
              ),
            ),
          );
          await tester.pump();
          await tester.pump(const Duration(milliseconds: 50));

          expect(
            tester.takeException(),
            isNull,
            reason: 'Exception while rendering $id at $surfaceSize',
          );
          expect(
            find.byType(ErrorWidget),
            findsNothing,
            reason: 'ErrorWidget mounted in $id at $surfaceSize',
          );
          expect(
            find.text('This component cannot be displayed.'),
            findsNothing,
            reason: 'UnknownNode fallback mounted in $id at $surfaceSize',
          );
        }

        await tester.pumpWidget(const SizedBox.shrink());
        await tester.pump(const Duration(seconds: 1));
      });
    }
  });
}
