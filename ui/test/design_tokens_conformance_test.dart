import 'dart:convert';
import 'dart:io';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

/// Authoritative `UK-5` conformance suite locking 1:1 hex, geometry, motion,
/// and typography parity with `E:\intochat\design\DESIGN.md` (§1–§7) on the
/// unified `UiColors` / `UiTokens` / `UiType` stack.
void main() {
  group('DESIGN.md §2 Colour Tokens — Light (Warm Paper)', () {
    const u = UiColors.intochatLight;
    const wp = UiColors.warmPaperLight;

    test('§2.1 Surfaces match DESIGN.md hexes', () {
      expect(u.surfacePage, const Color(0xFFFBFAF7));
      expect(u.surfaceSunk, const Color(0xFFF2EFE9));
      expect(u.surfaceCard, const Color(0xFFFFFFFF));
      expect(u.surfaceInk, const Color(0xFF17140F));
      expect(wp, u);
    });

    test('§2.2 Text tokens match DESIGN.md hexes', () {
      expect(u.textStrong, const Color(0xFF17140F));
      expect(u.textBody, const Color(0xFF2A251E));
      expect(u.textMuted, const Color(0xFF7C7264));
      expect(u.textSubtle, const Color(0xFF9C9182));
    });

    test('§2.3 Borders match DESIGN.md hexes', () {
      expect(u.borderHairline, const Color(0xFFE4DFD5));
      expect(u.borderInput, const Color(0xFFC2B9AB));
      expect(u.borderStrong, const Color(0xFF17140F));
    });

    test('§2.4 Accent & focus ring match DESIGN.md hexes', () {
      expect(u.accent, const Color(0xFF1F5EFF));
      expect(u.accentHover, const Color(0xFF1541C7));
      expect(u.accentTint, const Color(0xFFE7EEFF));
      expect(u.onAccent, const Color(0xFFFFFFFF));
      expect(u.ring, const Color(0x591F5EFF));
    });

    test('§2.5 Status pairs match DESIGN.md hexes', () {
      expect(u.done, const Color(0xFF12A150));
      expect(u.doneBg, const Color(0xFFE1F6EA));
      expect(u.working, const Color(0xFFE8A317));
      expect(u.workingBg, const Color(0xFFFCF1DA));
      expect(u.error, const Color(0xFFE0402F));
      expect(u.errorBg, const Color(0xFFFCE7E3));
      expect(u.idle, const Color(0xFF9C9182));
      expect(u.needsYou, const Color(0xFF1F5EFF));
      expect(u.needsYouBg, const Color(0xFFE7EEFF));
    });

    test('§2.6–§2.8 Chrome, chartContext, Desktop tones & Overlays match', () {
      expect(u.chrome, const Color(0xE6FFFFFF));
      expect(u.chromeBorder, const Color(0xFFE4DFD5));
      expect(u.titleBarFocused, const Color(0xFFF2EFE9));
      expect(u.titleBarBlurred, const Color(0xFFFBFAF7));
      expect(u.chartContext, const Color(0xFF9C9182));
      expect(u.accentOnInk, const Color(0xFF8FB0FF));

      expect(u.desktopCream, const Color(0xFFF2EFE9));
      expect(u.desktopSand, const Color(0xFFE6DFD2));
      expect(u.desktopInk, const Color(0xFF2A251E));
      expect(DesktopTone.cream.color(u), const Color(0xFFF2EFE9));
      expect(DesktopTone.sand.color(u), const Color(0xFFE6DFD2));
      expect(DesktopTone.ink.color(u), const Color(0xFF2A251E));

      expect(u.hoverOverlay, const Color(0x0A17140F));
      expect(u.barHoverOverlay, const Color(0x0F17140F));
      expect(u.selectedOverlay, const Color(0x1217140F));
    });
  });

  group('DESIGN.md §2 Colour Tokens — Dark (Warm Brown-Black)', () {
    const u = UiColors.intochatDark;
    const wp = UiColors.warmPaperDark;

    test('§2.1 Surfaces are warm brown-black, never cold blue-black', () {
      expect(u.surfacePage, const Color(0xFF17140F));
      expect(u.surfaceSunk, const Color(0xFF110F0B));
      expect(u.surfaceCard, const Color(0xFF2A251E));
      expect(u.surfaceInk, const Color(0xFF110F0B));
      // Warm brown-black invariant: red channel strictly exceeds blue channel.
      expect(u.surfacePage.r, greaterThan(u.surfacePage.b));
      expect(u.surfaceCard.r, greaterThan(u.surfaceCard.b));
      expect(wp, u);
    });

    test('§2.2 Text tokens match DESIGN.md hexes', () {
      expect(u.textStrong, const Color(0xFFFBFAF7));
      expect(u.textBody, const Color(0xFFF0ECE4));
      expect(u.textMuted, const Color(0xFF9C9182));
      expect(u.textSubtle, const Color(0xFF7C7264));
    });

    test('§2.3 Borders match DESIGN.md hexes', () {
      expect(u.borderHairline, const Color(0xFF423B31));
      expect(u.borderInput, const Color(0xFF5E554A));
      expect(u.borderStrong, const Color(0xFFF0ECE4));
    });

    test('§2.4 Accent & focus ring match DESIGN.md hexes (white onAccent)', () {
      expect(u.accent, const Color(0xFF4B7DFF));
      expect(u.accentHover, const Color(0xFF1F5EFF));
      expect(u.accentTint, const Color(0x294B7DFF));
      expect(u.onAccent, const Color(0xFFFFFFFF));
      expect(u.ring, const Color(0x734B7DFF));
    });

    test('§2.5 Status pairs match DESIGN.md hexes (16% dark status tints)', () {
      expect(u.done, const Color(0xFF8FE0AF));
      expect(u.doneBg, const Color(0x2912A150));
      expect(u.working, const Color(0xFFF6D28A));
      expect(u.workingBg, const Color(0x29E8A317));
      expect(u.error, const Color(0xFFF3A99F));
      expect(u.errorBg, const Color(0x29E0402F));
      expect(u.idle, const Color(0xFF7C7264));
      expect(u.needsYou, const Color(0xFF4B7DFF));
      expect(u.needsYouBg, const Color(0x294B7DFF));
    });

    test('§2.6–§2.8 Chrome, chartContext, Desktop tones & Overlays match', () {
      expect(u.chrome, const Color(0xE62A251E));
      expect(u.chromeBorder, const Color(0xFF423B31));
      expect(u.titleBarFocused, const Color(0xFF332D25));
      expect(u.titleBarBlurred, const Color(0xFF2A251E));
      expect(u.chartContext, const Color(0xFF9C9182));

      expect(u.desktopCream, const Color(0xFF1D1914));
      expect(u.desktopSand, const Color(0xFF231E17));
      expect(u.desktopInk, const Color(0xFF0D0B08));
      expect(DesktopTone.cream.color(u), const Color(0xFF1D1914));
      expect(DesktopTone.sand.color(u), const Color(0xFF231E17));
      expect(DesktopTone.ink.color(u), const Color(0xFF0D0B08));

      expect(u.hoverOverlay, const Color(0x14FBFAF7));
      expect(u.barHoverOverlay, const Color(0x1AFBFAF7));
      expect(u.selectedOverlay, const Color(0x1FFBFAF7));
      expect(u.onInk, const Color(0xFFFBFAF7));
      expect(u.bubbleMine, const Color(0xFFFBFAF7));
      expect(u.onBubbleMine, const Color(0xFF17140F));
    });
  });

  group('DESIGN.md §1.10, §3, §5 & §7 Typography, Geometry & Motion', () {
    test('Inter everywhere: zero monospace families or fallbacks', () {
      expect(UiType.sansFamily, 'Inter');
      expect(UiType.displayFamily, 'InterDisplay');
      expect(UiType.monoFamily, 'Inter');

      for (final fb in UiType.monoFallback) {
        expect(fb.toLowerCase(), isNot(contains('mono')));
        expect(fb.toLowerCase(), isNot(contains('consolas')));
        expect(fb.toLowerCase(), isNot(contains('menlo')));
      }

      final tabular = UiType.tabularStyle(13);
      expect(tabular.fontFamily, 'Inter');
      expect(
        tabular.fontFeatures,
        contains(const FontFeature.tabularFigures()),
      );

      final codeStyle = UiType.codeStyle(12, color: const Color(0xFF17140F));
      expect(codeStyle.fontFamily, 'Inter');
      expect(
        codeStyle.fontFeatures,
        contains(const FontFeature.tabularFigures()),
      );
    });

    test(
      'Radii, spacing, bar heights, and motion durations match DESIGN.md §4–§7',
      () {
        const t = UiTokens();
        expect(t.bar, 4);
        expect(t.xs, 6);
        expect(t.sm, 8);
        expect(t.button, 10);
        expect(t.input, 12);
        expect(t.card, 14);
        expect(t.window, 16);
        expect(t.bubble, 18);
        expect(t.panel, 20);
        expect(t.pill, 999);
        expect(t.osBarHeight, 32);
        expect(t.titleBarHeight, 38);
        expect(t.buttonHeight, 36);
        expect(t.buttonSmallHeight, 30);

        expect(t.p2, 2);
        expect(t.p6, 6);
        expect(t.p10, 10);
        expect(t.p14, 14);
        expect(t.p18, 18);
        expect(t.p28, 28);
        expect(t.p56, 56);

        expect(t.fast, const Duration(milliseconds: 120));
        expect(t.base, const Duration(milliseconds: 200));
        expect(t.slow, const Duration(milliseconds: 340));
        expect(t.skeleton, const Duration(milliseconds: 1100));
        expect(t.hintDelay, const Duration(milliseconds: 350));
      },
    );

    testWidgets('UiColors.of defaults to Warm Paper in light & dark modes', (
      tester,
    ) async {
      late UiColors resolvedLight;
      late UiColors resolvedDark;

      await tester.pumpWidget(
        MaterialApp(
          theme: ThemeData(brightness: Brightness.light),
          home: Builder(
            builder: (context) {
              resolvedLight = UiColors.of(context);
              return const SizedBox();
            },
          ),
        ),
      );
      expect(resolvedLight.preset, IcStylePreset.warmPaper);
      expect(resolvedLight.surfacePage, const Color(0xFFFBFAF7));

      await tester.pumpWidget(
        MaterialApp(
          key: UniqueKey(),
          theme: ThemeData(brightness: Brightness.dark),
          home: Builder(
            builder: (context) {
              resolvedDark = UiColors.of(context);
              return const SizedBox();
            },
          ),
        ),
      );
      expect(resolvedDark.preset, IcStylePreset.warmPaper);
      expect(resolvedDark.surfacePage, const Color(0xFF17140F));
    });
  });

  group('IcDensity Mode Parity (Compact / Comfortable / Spacious)', () {
    test('UiTokens.forDensity & UiThemeSeeds.toUiTokens match FigCraft IcDensity verbatim', () {
      final compact = UiThemeSeeds.warmPaper
          .copyWith(density: UiDensity.compact)
          .toUiTokens();
      final comfortable = UiThemeSeeds.warmPaper
          .copyWith(density: UiDensity.comfortable)
          .toUiTokens();
      final spacious = UiThemeSeeds.warmPaper
          .copyWith(density: UiDensity.spacious)
          .toUiTokens();

      expect(compact.rowHeight, IcDensityCompact.rowHeight);
      expect(comfortable.rowHeight, IcDensityComfortable.rowHeight);
      expect(spacious.rowHeight, IcDensitySpacious.rowHeight);
      expect([compact.rowHeight, comfortable.rowHeight, spacious.rowHeight], [28, 32, 36]);

      expect([compact.rowTableHeight, comfortable.rowTableHeight, spacious.rowTableHeight], [38, 44, 50]);
      expect([compact.buttonSmallHeight, comfortable.buttonSmallHeight, spacious.buttonSmallHeight], [26, 30, 34]);
      expect([compact.buttonHeight, comfortable.buttonHeight, spacious.buttonHeight], [32, 36, 40]);
      expect([compact.buttonLargeHeight, comfortable.buttonLargeHeight, spacious.buttonLargeHeight], [36, 40, 44]);
      expect([compact.iconButtonSize, comfortable.iconButtonSize, spacious.iconButtonSize], [24, 28, 32]);
      expect([compact.iconButtonSmallSize, comfortable.iconButtonSmallSize, spacious.iconButtonSmallSize], [20, 24, 28]);
      expect([compact.controlPadXSm, comfortable.controlPadXSm, spacious.controlPadXSm], [8, 10, 12]);
      expect([compact.controlPadXMd, comfortable.controlPadXMd, spacious.controlPadXMd], [12, 14, 18]);
      expect([compact.cardPad, comfortable.cardPad, spacious.cardPad], [14, 18, 22]);
      expect([compact.sheetPad, comfortable.sheetPad, spacious.sheetPad], [20, 24, 28]);
    });
  });

  group('FigCraft <-> Flutter <-> C# Conformance Guard', () {
    Directory resolveUiDir() {
      final cwd = Directory.current;
      if (File('${cwd.path}/pubspec.yaml').existsSync()) return cwd;
      final sub = Directory('${cwd.path}/ui');
      if (File('${sub.path}/pubspec.yaml').existsSync()) return sub;
      throw StateError('Could not locate ui/ directory from ${cwd.path}');
    }

    test('design/figcraft_tokens.g.dart and ui/lib/src/generated/figcraft_tokens.g.dart are byte-identical', () {
      final uiDir = resolveUiDir();
      final prodTokens = File('${uiDir.path}/lib/src/generated/figcraft_tokens.g.dart');
      expect(prodTokens.existsSync(), isTrue, reason: 'Missing ${prodTokens.path}');

      final designDir = Directory('${uiDir.parent.parent.path}/design');
      final designTokens = File('${designDir.path}/figcraft_tokens.g.dart');
      if (designDir.existsSync() && designTokens.existsSync()) {
        final designBytes = designTokens.readAsBytesSync();
        final prodBytes = prodTokens.readAsBytesSync();
        expect(
          prodBytes,
          equals(designBytes),
          reason:
              'figcraft_tokens.g.dart drifted between ${designTokens.path} and ${prodTokens.path}. Run scripts/sync-figcraft.ps1.',
        );
      }
    });

    test('every figcraft.connect.json entry maps to real Flutter and C# symbols', () {
      final uiDir = resolveUiDir();
      final repoRoot = uiDir.parent;
      final prodConnect = File('${uiDir.path}/lib/src/generated/figcraft.connect.json');
      expect(prodConnect.existsSync(), isTrue, reason: 'Missing ${prodConnect.path}');

      final designConnect = File('${repoRoot.parent.path}/design/figcraft.connect.json');
      if (designConnect.existsSync()) {
        expect(
          prodConnect.readAsBytesSync(),
          equals(designConnect.readAsBytesSync()),
          reason: 'figcraft.connect.json drifted between design and production ui.',
        );
      }

      final json = jsonDecode(prodConnect.readAsStringSync()) as Map<String, dynamic>;
      final links = (json['links'] as List).cast<Map<String, dynamic>>();
      expect(links, isNotEmpty);

      final csharpSources = <String>[
        File('${repoRoot.path}/src/IntoChat.OS.UI/Kit.cs').readAsStringSync(),
        File('${repoRoot.path}/src/IntoChat.OS.UI/KitControlBuilders.cs').readAsStringSync(),
        File('${repoRoot.path}/src/Modules/Workspace/Contracts/UI/ScreenControlKit.cs').readAsStringSync(),
        for (final entity in Directory('${repoRoot.path}/framework/src/DigitalBrain/UI').listSync(recursive: true))
          if (entity is File && entity.path.endsWith('.cs')) entity.readAsStringSync(),
      ].join('\n');

      final csharpTargetRegex = RegExp(r'^//\s*C#\s*Kit:\s*(.+)$', multiLine: true);
      final csharpSymbolRegex = RegExp(r'(?:ui\.)?(?:new\s+)?([A-Za-z_][A-Za-z0-9_]*)\s*\(');

      for (final link in links) {
        final component = (link['component'] as String? ?? '').trim();
        final importPath = (link['importPath'] as String? ?? '').trim();
        final flutterSymbol = (link['name'] as String? ?? '').trim();
        final template = (link['template'] as String? ?? '').trim();

        expect(component, isNotEmpty);
        expect(importPath, startsWith('package:intochat_os_flutter_shell/'));
        expect(flutterSymbol, isNotEmpty);
        expect(template, isNotEmpty);

        final relDartPath = importPath.replaceFirst('package:intochat_os_flutter_shell/', 'lib/');
        final dartFile = File('${uiDir.path}/$relDartPath');
        expect(
          dartFile.existsSync(),
          isTrue,
          reason: 'Component "$component" points to missing Dart file: ${dartFile.path}',
        );

        final dartSource = dartFile.readAsStringSync();
        final declRegex = RegExp(
          '(?:class|typedef|enum|mixin)\\s+${RegExp.escape(flutterSymbol)}\\b',
        );
        expect(
          declRegex.hasMatch(dartSource),
          isTrue,
          reason: 'Component "$component" symbol "$flutterSymbol" not declared in ${dartFile.path}',
        );

        final csharpLineMatch = csharpTargetRegex.firstMatch(template);
        expect(
          csharpLineMatch,
          isNotNull,
          reason: 'Component "$component" template is missing "// C# Kit: ..." mapping.',
        );
        final csharpMapping = csharpLineMatch!.group(1)!.trim();
        expect(csharpMapping, isNotEmpty);

        final csharpSymbols = csharpSymbolRegex
            .allMatches(csharpMapping)
            .map((m) => m.group(1)!)
            .toList();
        expect(
          csharpSymbols,
          isNotEmpty,
          reason: 'Component "$component" has no callable C# symbol in "$csharpMapping".',
        );

        for (final sym in csharpSymbols) {
          final csDeclRegex = RegExp(
            '(?:class|record|struct|interface|enum)\\s+${RegExp.escape(sym)}\\b|\\b${RegExp.escape(sym)}\\s*(?:<[^>]+>)?\\s*\\(',
          );
          expect(
            csDeclRegex.hasMatch(csharpSources),
            isTrue,
            reason: 'Component "$component" C# target "$sym" not found in Kit / ScreenControlKit / DigitalBrain.UI.',
          );
        }
      }
    });
  });
}
