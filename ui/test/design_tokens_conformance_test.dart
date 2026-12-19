import 'dart:async';
import 'dart:convert';
import 'dart:io';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/src/components/browser/embedded_browser_windows.dart';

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
        expect(t.osBarHeight, 48);
        expect(t.osBarBtnHeight, 36);
        expect(t.osDockSlot, 40);
        expect(t.osDockIcon, 26);
        expect(t.titleBarHeight, 38);
        expect(t.windowFocusBorder, 1.5);
        expect(t.windowBlurBorder, 1);
        expect(t.windowFocusHaloAlpha, 0.14);
        expect(t.windowInactiveDim, 0.94);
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
      expect(
        [compact.rowHeight, comfortable.rowHeight, spacious.rowHeight],
        [28, 32, 36],
      );

      expect(
        [
          compact.rowTableHeight,
          comfortable.rowTableHeight,
          spacious.rowTableHeight,
        ],
        [38, 44, 50],
      );
      expect(
        [
          compact.buttonSmallHeight,
          comfortable.buttonSmallHeight,
          spacious.buttonSmallHeight,
        ],
        [26, 30, 34],
      );
      expect(
        [compact.buttonHeight, comfortable.buttonHeight, spacious.buttonHeight],
        [32, 36, 40],
      );
      expect(
        [
          compact.buttonLargeHeight,
          comfortable.buttonLargeHeight,
          spacious.buttonLargeHeight,
        ],
        [36, 40, 44],
      );
      expect(
        [
          compact.iconButtonSize,
          comfortable.iconButtonSize,
          spacious.iconButtonSize,
        ],
        [24, 28, 44],
      );
      expect(
        [
          compact.iconButtonSmallSize,
          comfortable.iconButtonSmallSize,
          spacious.iconButtonSmallSize,
        ],
        [20, 24, 28],
      );
      expect(
        [
          compact.controlPadXSm,
          comfortable.controlPadXSm,
          spacious.controlPadXSm,
        ],
        [8, 10, 12],
      );
      expect(
        [
          compact.controlPadXMd,
          comfortable.controlPadXMd,
          spacious.controlPadXMd,
        ],
        [12, 14, 18],
      );
      expect(
        [compact.cardPad, comfortable.cardPad, spacious.cardPad],
        [14, 18, 22],
      );
      expect(
        [compact.sheetPad, comfortable.sheetPad, spacious.sheetPad],
        [20, 24, 28],
      );
    });
  });

  group('FigCraft CodeConnect Manifest Schema Guard', () {
    Directory resolveUiDir() {
      final cwd = Directory.current;
      if (File('${cwd.path}/pubspec.yaml').existsSync()) return cwd;
      final sub = Directory('${cwd.path}/ui');
      if (File('${sub.path}/pubspec.yaml').existsSync()) return sub;
      throw StateError('Could not locate ui/ directory from ${cwd.path}');
    }

    test('figcraft.connect.json uses only the public Flutter UI barrel and has 35 valid entries', () {
      final uiDir = resolveUiDir();
      final prodConnect = File(
        '${uiDir.path}/lib/src/generated/figcraft.connect.json',
      );
      expect(
        prodConnect.existsSync(),
        isTrue,
        reason: 'Missing ${prodConnect.path}',
      );

      final json =
          jsonDecode(prodConnect.readAsStringSync()) as Map<String, dynamic>;
      expect(json['version'], 1);
      final links = (json['links'] as List).cast<Map<String, dynamic>>();
      expect(links.length, greaterThanOrEqualTo(35));

      for (final link in links) {
        expect(link['component'] as String, isNotEmpty);
        expect(
          link['importPath'],
          'package:intochat_os_flutter_shell/intochat_os_ui.dart',
          reason: 'CodeConnect must bind to the public barrel, never private src/ paths.',
        );
        expect(link['language'], 'flutter');
        expect(link['name'] as String, isNotEmpty);
        expect(link['template'] as String, startsWith('// C# Kit: '));
      }

      const exportedV2Symbols = <Type>[
        UiBadge,
        UiHoverHint,
        UiInlineSave,
        UiKeyCap,
        UiListItem,
        UiMenu,
        UiMixButton,
        UiMixCheckbox,
        UiMixCombobox,
        UiMixField,
        UiMixIconButton,
        UiMixInfoBar,
        UiMixRadio,
        UiMixSelect,
        UiMixSurface,
        UiMixTabs,
        UiMixToastBody,
        UiMixToggle,
        UiPopover,
        UiSegmentedControl,
        UiSheet,
        UiStatusChip,
        UiLottie,
        UiAdaptiveToolbar,
        UiOverflowSafeActionRow,
        UiErrorBoundaryCard,
        UiCodeFeatureBlock,
        UiMasteryBadge,
        UiVaultCustodyPrompt,
        UiMetricTile,
        UiSplitPane,
        UiMasterDetail,
        NavigationCoordinator,
        UiMotion,
        UiSharedAxisTransition,
        UiFadeThroughTransition,
        UiHeroShellWrapper,
      ];
      expect(exportedV2Symbols, hasLength(37));

      final linkNames = {for (final l in links) l['name'] as String};
      for (final symbol in [
        'UiLottie',
        'UiAdaptiveToolbar',
        'UiOverflowSafeActionRow',
        'UiErrorBoundaryCard',
        'UiCodeFeatureBlock',
        'UiMasteryBadge',
        'UiVaultCustodyPrompt',
        'UiMetricTile',
        'UiSplitPane',
        'UiMasterDetail',
      ]) {
        expect(linkNames, contains(symbol));
      }
    });

    testWidgets(
      'all bundled icons, illustrations, and lottie assets load cleanly',
      (tester) async {
        final uiDir = resolveUiDir();
        for (final folder in ['icons', 'illustrations', 'lottie']) {
          final dir = Directory('${uiDir.path}/assets/$folder');
          expect(dir.existsSync(), isTrue, reason: 'Missing ${dir.path}');
          final files = dir.listSync().whereType<File>().toList();
          expect(files, isNotEmpty, reason: 'Empty asset folder ${dir.path}');
          for (final file in files) {
            final fileName = file.uri.pathSegments.last;
            final data = await rootBundle.load('assets/$folder/$fileName');
            expect(
              data.lengthInBytes,
              greaterThan(0),
              reason: 'Empty asset assets/$folder/$fileName',
            );
          }
        }
      },
    );

    test('resolveHttpOrigin safely handles file:// and unix:// URIs without StateError', () {
      expect(
        resolveHttpOrigin(Uri.parse('file:///E:/intochat/intochat/ui/')),
        'http://127.0.0.1:5000',
      );
      expect(
        resolveHttpOrigin(Uri.parse('unix:///var/run/intochat.sock')),
        'http://127.0.0.1:5000',
      );
      expect(
        resolveHttpOrigin(Uri.parse('https://os.intochat.io/apps')),
        'https://os.intochat.io',
      );
      expect(
        resolveArtCraftWebUrl(
          '/artcraft/photocraft/index.html',
          hint: 'photocraft',
          isWeb: true,
          baseUri: Uri.parse('http://'),
        ),
        '/artcraft/photocraft/index.html',
      );
    });

    test('NavigationCoordinator cancels stale concurrent navigations and clear()', () async {
      final gate1 = Completer<bool>();
      final gate2 = Completer<bool>();
      var guardCount = 0;
      final arrived = <String>[];

      final nav = NavigationCoordinator(
        onNavigate: (entry) async => arrived.add(entry.targetUri),
        onDepartureGuard: (_, _, {required force}) {
          guardCount++;
          return guardCount == 1 ? gate1.future : gate2.future;
        },
      );

      expect(await nav.navigateTo('app://a', triggerCallbacks: false), isTrue);
      expect(arrived, isEmpty);
      expect(
        await nav.navigateTo('app://b', checkDepartureGuard: false),
        isTrue,
      );
      expect(arrived, ['app://b']);

      // Concurrent double navigateBack() before first departure guard resolves.
      final back1 = nav.navigateBack();
      final back2 = nav.navigateBack();
      gate2.complete(true);
      gate1.complete(true);

      final results = await Future.wait([back1, back2]);
      expect(results, [false, true]);
      expect(nav.currentIndex, 0);
      expect(nav.current?.targetUri, 'app://a');
      expect(arrived, ['app://b', 'app://a']);

      // clear() during an in-flight navigateTo cancels stale continuation.
      final clearGate = Completer<bool>();
      final nav2 = NavigationCoordinator(
        onNavigate: (entry) async => arrived.add(entry.targetUri),
        onDepartureGuard: (_, _, {required force}) => clearGate.future,
      );
      await nav2.navigateTo('app://start');
      final stale = nav2.navigateTo('app://stale');
      nav2.clear();
      clearGate.complete(true);
      expect(await stale, isFalse);
      expect(nav2.currentIndex, -1);
      expect(nav2.entries, isEmpty);
    });

    testWidgets(
      'EmbeddedBrowser blocks file://, javascript:, data:, unix://, and empty-host URIs',
      (tester) async {
        debugBrowserPlatformSupported = true;
        addTearDown(() => debugBrowserPlatformSupported = null);
        for (final badUri in const [
          'file:///C:/Windows/System32/drivers/etc/hosts',
          'javascript:alert(1)',
          'data:text/html,<script>alert(1)</script>',
          'unix:///tmp/intochat.sock',
          'http://',
          '',
        ]) {
          await tester.pumpWidget(
            MaterialApp(
              theme: UiTheme.light('intochat'),
              home: Scaffold(
                body: EmbeddedBrowser(
                  key: ValueKey(badUri),
                  uri: badUri,
                  onConnect: null,
                  onDisconnect: null,
                ),
              ),
            ),
          );
          await tester.pumpAndSettle();
          expect(
            find.text('Choose an HTTP or HTTPS page to display.'),
            findsOneWidget,
            reason: 'Expected blocked state for $badUri',
          );
          expect(tester.takeException(), isNull);
        }
      },
    );

    testWidgets(
      'AdaptiveToolbar row and WorkbenchPage keep ActionRow bounded and unclipped at 320px/390px',
      (tester) async {
        final ctx = NodeContext(
          view: 'owner/apps/market/view',
          generation: 1,
          send: (_) async => null,
        );

        const toolbarRowNode = RowNode(
          children: [
            HeadingNode(value: 'Marketplace Skill', level: 2, subtitle: null),
            SpacerNode(size: 0),
            ActionRowNode(
              maxVisible: 3,
              overflowLabel: 'More',
              gap: 'sm',
              alignment: 'end',
              automationName: 'Skill actions',
              actions: [
                TagPillNode(
                  label: 'Verified Skill',
                  tone: 'accent',
                  icon: null,
                ),
                ButtonNode(
                  key: 'install',
                  label: 'Install',
                  command: Command(
                    target: '.',
                    signal: 'Install',
                    args: null,
                    props: null,
                  ),
                  intent: null,
                  tone: 'accent',
                  enabled: true,
                  visible: true,
                  small: false,
                  loading: false,
                  style: null,
                  variant: null,
                  size: null,
                  tooltip: null,
                  leading: null,
                  trailing: null,
                  icon: null,
                  automationName: 'Install',
                ),
                ButtonNode(
                  key: 'inspect',
                  label: 'Inspect',
                  command: Command(
                    target: '.',
                    signal: 'Inspect',
                    args: null,
                    props: null,
                  ),
                  intent: null,
                  tone: 'neutral',
                  enabled: true,
                  visible: true,
                  small: false,
                  loading: false,
                  style: null,
                  variant: null,
                  size: null,
                  tooltip: null,
                  leading: null,
                  trailing: null,
                  icon: null,
                  automationName: 'Inspect',
                ),
                ButtonNode(
                  key: 'uninstall',
                  label: 'Uninstall',
                  command: Command(
                    target: '.',
                    signal: 'Uninstall',
                    args: null,
                    props: null,
                  ),
                  intent: null,
                  tone: 'neutral',
                  enabled: true,
                  visible: true,
                  small: false,
                  loading: false,
                  style: null,
                  variant: null,
                  size: null,
                  tooltip: null,
                  leading: null,
                  trailing: null,
                  icon: null,
                  automationName: 'Uninstall',
                ),
              ],
            ),
          ],
          gap: 8,
          padding: 0,
          extents: null,
        );

        final workbench = WorkbenchPageNode(
          key: 'market-page',
          title: 'Marketplace & Verified Skills',
          subtitle: null,
          headerActions: toolbarRowNode.children.last,
          banner: null,
          toolbar: null,
          stage: const TagPillNode(
            label: 'Neuro-symbolic',
            tone: 'accent',
            icon: null,
          ),
          padStage: true,
          automationName: 'Marketplace page',
        );

        for (final width in const [320.0, 390.0]) {
          await tester.binding.setSurfaceSize(Size(width, 720));
          final errors = <FlutterErrorDetails>[];
          final prev = FlutterError.onError;
          FlutterError.onError = errors.add;

          await tester.pumpWidget(
            MaterialApp(
              theme: UiTheme.light('intochat'),
              home: Scaffold(
                body: Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    NodeRenderer.render(toolbarRowNode, ctx),
                    Expanded(child: NodeRenderer.render(workbench, ctx)),
                  ],
                ),
              ),
            ),
          );
          await tester.pumpAndSettle();

          expect(
            errors.where((e) => e.toString().contains('overflowed')),
            isEmpty,
            reason: 'No RenderFlex overflow at width $width',
          );
          expect(
            find.byKey(const ValueKey('action-row-overflow-menu')),
            findsWidgets,
            reason:
                'ActionRow inside toolbar/workbench must collapse at $width',
          );
          FlutterError.onError = prev;
        }
        await tester.binding.setSurfaceSize(null);
      },
    );

    testWidgets(
      'UiLottie updates playback state when disableAnimations changes at runtime',
      (tester) async {
        Widget buildAt(bool disableAnimations) => MediaQuery(
          data: MediaQueryData(disableAnimations: disableAnimations),
          child: MaterialApp(
            theme: UiTheme.light('intochat'),
            home: const Scaffold(
              body: UiLottie(
                asset: 'assets/lottie/ino_thinking.json',
                fallbackIcon: 'sparkles',
                semanticsLabel: 'Thinking',
              ),
            ),
          ),
        );

        await tester.pumpWidget(buildAt(false));
        await tester.pump();
        await tester.pumpWidget(buildAt(true));
        await tester.pumpAndSettle();

        expect(find.bySemanticsLabel('Thinking'), findsOneWidget);
        expect(find.byType(Icon), findsOneWidget);
      },
    );
  });
}
