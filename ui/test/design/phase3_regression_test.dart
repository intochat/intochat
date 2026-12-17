import 'dart:async';
import 'dart:io';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/desktop/bar/os_bar.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/src/components/browser/embedded_browser_windows.dart';
import 'package:intochat_os_flutter_shell/src/wire/wire_control_parsers.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/chat_call_coordinator.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/chat_thread_view.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/chat_workspace_client.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/chat_workspace_controller.dart';

Widget _themedApp({
  required Widget child,
  ThemeData? theme,
  MediaQueryData? mediaQuery,
}) {
  Widget home = Scaffold(body: child);
  if (mediaQuery != null) {
    home = MediaQuery(data: mediaQuery, child: home);
  }
  return MaterialApp(theme: theme ?? UiTheme.light('intochat'), home: home);
}

void main() {
  group('Bug 1: non-HTTP URI origin safety across artcraft_web_url, embedded_browser_windows, OsBar', () {
    test('resolveHttpOrigin handles file:// with authority, unix://, os://, relative, and HTTP(S) URIs', () {
      final cases = <(Uri?, String, String)>[
        (
          Uri.parse('file:///E:/intochat/intochat/ui/'),
          'http://127.0.0.1:5000',
          'file:/// with authority',
        ),
        (
          Uri.parse('unix:///var/run/intochat.sock'),
          'http://127.0.0.1:5000',
          'unix:// socket',
        ),
        (
          Uri.parse('os://window/open?app=ino'),
          'http://127.0.0.1:5000',
          'os:// shell URI',
        ),
        (
          Uri.parse('/artcraft/photocraft/index.html'),
          'http://127.0.0.1:5000',
          'relative path',
        ),
        (Uri.parse('http://'), 'http://127.0.0.1:5000', 'empty host http://'),
        (null, 'http://127.0.0.1:5000', 'null URI'),
        (
          Uri.parse('http://127.0.0.1:5080/mcp'),
          'http://127.0.0.1:5080',
          'loopback HTTP',
        ),
        (
          Uri.parse('https://studio.intochat.io:8443/app'),
          'https://studio.intochat.io:8443',
          'HTTPS with port',
        ),
      ];

      // Confirm Uri.base-like file:/// URI actually has hasAuthority == true
      // (which previously caused .origin to throw StateError).
      final desktopFileUri = Uri.parse('file:///E:/intochat/intochat/ui/');
      expect(desktopFileUri.hasAuthority, isTrue);

      for (final (uri, expected, label) in cases) {
        expect(resolveHttpOrigin(uri), expected, reason: label);
      }
      expect(resolveHttpOrigin(desktopFileUri, fallback: ''), isEmpty);
    });

    test(
      'resolveArtCraftWebUrl never throws on file:// or unix:// baseUri',
      () {
        for (final base in [
          Uri.parse('file:///E:/intochat/intochat/ui/'),
          Uri.parse('unix:///tmp/intochat.sock'),
        ]) {
          expect(
            resolveArtCraftWebUrl(
              'http://localhost:18082/',
              hint: 'photocraft',
              isWeb: true,
              baseUri: base,
            ),
            'http://localhost:18082/',
          );
        }
        expect(
          resolveArtCraftWebUrl(
            '/artcraft/photocraft/index.html?doc=demo',
            hint: 'photocraft',
            isWeb: true,
            baseUri: Uri.parse('https://app.intochat.io/'),
          ),
          'https://app.intochat.io/artcraft/photocraft/index.html?doc=demo',
        );
      },
    );

    testWidgets(
      'EmbeddedBrowser mounts root-relative studio URI safely without throwing StateError',
      (tester) async {
        await tester.pumpWidget(
          _themedApp(
            child: const EmbeddedBrowser(
              uri: '/artcraft/photocraft/index.html',
              onConnect: null,
              onDisconnect: null,
            ),
          ),
        );
        await tester.pump();
        expect(tester.takeException(), isNull);
      },
    );

    testWidgets(
      'OsBar opens LAN peers and browser panels without throwing on desktop file:// Uri.base',
      (tester) async {
        await tester.binding.setSurfaceSize(const Size(1280, 760));
        addTearDown(() => tester.binding.setSurfaceSize(null));

        await tester.pumpWidget(
          _themedApp(
            child: const Align(
              alignment: Alignment.bottomCenter,
              child: OsBar(
                showDock: false,
                showBarCompute: false,
                showBarNotifications: false,
                showBarClock: false,
              ),
            ),
          ),
        );
        await tester.pump();

        await tester.tap(find.byKey(const ValueKey('os-bar-lan-peers-button')));
        await tester.pump();
        expect(tester.takeException(), isNull);

        // Dismiss dialog and verify browser button as well.
        Navigator.of(tester.element(find.byType(Dialog))).pop();
        await tester.pumpAndSettle();

        await tester.tap(find.byKey(const ValueKey('os-bar-browser-button')));
        await tester.pump();
        expect(tester.takeException(), isNull);
      },
    );
  });

  group(
    'Bug 2: FastChildControlKind.form and ViewHost retry / ErrorBoundary',
    () {
      test('parseFastChildControlKind recognizes control.form only when fields are non-empty', () {
        expect(
          parseFastChildControlKind('control.form', {
            'fields': [
              {'key': 'apiKey', 'label': 'API Key', 'kind': 'Text'},
            ],
          }),
          FastChildControlKind.form,
        );
        expect(
          parseFastChildControlKind('control.form', {'fields': const []}),
          isNull,
        );
        expect(parseFastChildControlKind('control.form', const {}), isNull);
      });

      testWidgets(
        'NeuronRef control.form renders FormView synchronously on Frame 1 without HTTP ViewHost',
        (tester) async {
          var referenceInvoked = false;
          final sent = <Map<String, dynamic>>[];

          const node = NeuronRefNode(
            refKind: 'child',
            neuronUri: 'provider-form',
            neuronType: 'control.form',
            props: {
              'submitLabel': 'Save provider',
              'automationName': 'Provider settings',
              'fields': [
                {
                  'key': 'endpoint',
                  'label': 'Endpoint',
                  'kind': 'Text',
                  'value': 'https://api.example.test',
                },
              ],
            },
          );

          final ctx = NodeContext(
            view: 'owner/apps/settings/view',
            generation: 1,
            reference: (_, _, _) {
              referenceInvoked = true;
              return const SizedBox.shrink();
            },
            send: (event) async {
              sent.add(event.toJson());
              return null;
            },
          );

          await tester.pumpWidget(
            _themedApp(
              child: Builder(builder: (_) => NodeRenderer.render(node, ctx)),
            ),
          );
          // Synchronous Frame 1 assertion (no pumpAndSettle needed for HTTP fetch).
          expect(referenceInvoked, isFalse);
          expect(find.byKey(const ValueKey('embed-skeleton')), findsNothing);
          expect(
            find.byKey(const ValueKey('form_field_endpoint')),
            findsOneWidget,
          );
          expect(find.byKey(const ValueKey('form_submit')), findsOneWidget);

          await tester.enterText(
            find.byKey(const ValueKey('form_field_endpoint')),
            'https://custom.endpoint.test',
          );
          await tester.tap(find.byKey(const ValueKey('form_submit')));
          await tester.pumpAndSettle();

          expect(
            sent.where(
              (e) => e['kind'] == 'act' && e['target'] == 'provider-form',
            ),
            isNotEmpty,
          );
        },
      );

      testWidgets(
        'ViewHost retries transient 503/409 once on child load and recovers cleanly',
        (tester) async {
          for (final status in [503, 409]) {
            var attempts = 0;
            await tester.pumpWidget(
              _themedApp(
                child: ViewHost(
                  key: ValueKey('retry-$status'),
                  kind: 'child',
                  name: 'owner/apps/settings/children/panel-$status',
                  actNeuron: 'owner/apps/settings',
                  childPath: 'panel-$status',
                  inlineChild: true,
                  refreshEvery: const Duration(minutes: 5),
                  overrides: ViewHostOverrides(
                    watch: (_, _) => const Stream.empty(),
                    load: (_, _) async {
                      attempts++;
                      if (attempts == 1) {
                        throw UiRequestException(
                          'GET',
                          '/apps/settings/children/panel-$status',
                          status,
                          '{"error":"Transient conflict $status"}',
                        );
                      }
                      return PublishedViewPayload(
                        generation: 1,
                        view: AppView.fromJson(const {
                          'root': {
                            'kind': 'text',
                            'value': 'Recovered child view',
                            'tone': 'body',
                            'tabular': false,
                            'mono': false,
                            'size': 14.0,
                          },
                        }),
                      );
                    },
                  ),
                ),
              ),
            );

            await tester.pump(const Duration(milliseconds: 200));
            await tester.pumpAndSettle();

            expect(
              attempts,
              2,
              reason: 'HTTP $status should retry exactly once',
            );
            expect(find.text('Recovered child view'), findsOneWidget);
            expect(find.byType(UiErrorBoundaryCard), findsNothing);
          }
        },
      );

      testWidgets(
        'ViewHost renders UiErrorBoundaryCard with sanitized FriendlyError and Retry on persistent error',
        (tester) async {
          var attempts = 0;
          await tester.pumpWidget(
            _themedApp(
              child: ViewHost(
                kind: 'view',
                name: 'owner/apps/market/view',
                refreshEvery: const Duration(minutes: 5),
                overrides: ViewHostOverrides(
                  watch: (_, _) => const Stream.empty(),
                  load: (_, _) async {
                    attempts++;
                    if (attempts == 1) {
                      throw UiRequestException(
                        'GET',
                        '/apps/node',
                        503,
                        'System.TimeoutException: Timed out\n   at IntoChat.OS.Foo.Bar()\n--- End of stack trace',
                      );
                    }
                    return PublishedViewPayload(
                      generation: 2,
                      view: AppView.fromJson(const {
                        'root': {
                          'kind': 'text',
                          'value': 'Marketplace ready',
                          'tone': 'body',
                          'tabular': false,
                          'mono': false,
                          'size': 14.0,
                        },
                      }),
                    );
                  },
                ),
              ),
            ),
          );
          await tester.pumpAndSettle();

          expect(find.byType(UiErrorBoundaryCard), findsOneWidget);
          expect(find.textContaining('Could not load'), findsOneWidget);
          // Sanitized FriendlyError must never leak raw C# stack traces inline.
          expect(find.textContaining('System.TimeoutException'), findsNothing);
          expect(find.text('Retry'), findsOneWidget);

          await tester.tap(find.text('Retry'));
          await tester.pumpAndSettle();

          expect(attempts, 2);
          expect(find.text('Marketplace ready'), findsOneWidget);
        },
      );
    },
  );

  group('Bug 4: UiOverflowSafeActionRow & UiCodeFeatureBlock', () {
    testWidgets(
      'UiOverflowSafeActionRow keeps Uninstall unclipped across 1024x768, 800x600, and 390x844',
      (tester) async {
        for (final size in const [
          Size(1024, 768),
          Size(800, 600),
          Size(390, 844),
        ]) {
          await tester.binding.setSurfaceSize(size);
          final errors = <FlutterErrorDetails>[];
          final prev = FlutterError.onError;
          FlutterError.onError = errors.add;

          var uninstalled = 0;
          await tester.pumpWidget(
            _themedApp(
              child: Align(
                alignment: Alignment.topLeft,
                child: ConstrainedBox(
                  constraints: BoxConstraints(maxWidth: size.width - 32),
                  child: UiOverflowSafeActionRow(
                    maxVisible: size.width <= 480 ? 2 : 3,
                    actions: [
                      UiMixButton.preset(label: 'Install', onPressed: () {}),
                      UiMixButton.preset(
                        label: 'Inspect',
                        style: UiMixButtonStyle.secondary,
                        onPressed: () {},
                      ),
                      UiMixButton.preset(
                        label: 'Uninstall',
                        style: UiMixButtonStyle.danger,
                        onPressed: () => uninstalled++,
                      ),
                    ],
                  ),
                ),
              ),
            ),
          );
          await tester.pumpAndSettle();

          expect(
            errors.where((e) => e.toString().contains('overflowed')),
            isEmpty,
            reason: 'No RenderFlex overflow at $size',
          );

          final inlineUninstall = find.text('Uninstall');
          if (inlineUninstall.evaluate().isNotEmpty) {
            final textWidget = tester.widget<Text>(inlineUninstall.first);
            expect(textWidget.overflow, isNot(TextOverflow.ellipsis));
            await tester.tap(inlineUninstall.first);
            await tester.pumpAndSettle();
          } else {
            final more = find.byKey(const ValueKey('action-row-overflow-menu'));
            expect(
              more,
              findsOneWidget,
              reason: 'Excess actions must spill into More menu at $size',
            );
            await tester.tap(more);
            await tester.pumpAndSettle();
            expect(find.text('Uninstall'), findsOneWidget);
            await tester.tap(find.text('Uninstall').last);
            await tester.pumpAndSettle();
          }
          expect(uninstalled, 1, reason: 'Uninstall callback fires at $size');

          FlutterError.onError = prev;
        }
        await tester.binding.setSurfaceSize(null);
      },
    );

    testWidgets(
      'UiCodeFeatureBlock renders Gherkin with Inter + tabular figures and never JetBrainsMono',
      (tester) async {
        const feature = '''@acceptance
Feature: Workspace action row
  Scenario: Overflow menu reveals secondary actions
    Given an action row with maxVisible 2
    When the user taps More
    Then Uninstall is visible and clickable''';

        await tester.pumpWidget(
          _themedApp(
            child: const UiCodeFeatureBlock(
              title: 'action_row.feature',
              language: 'gherkin',
              code: feature,
            ),
          ),
        );
        await tester.pumpAndSettle();

        expect(find.text('action_row.feature'), findsOneWidget);
        expect(find.text('GHERKIN'), findsOneWidget);
        expect(find.text('Copy'), findsOneWidget);

        final richText = tester.widget<SelectableText>(
          find.byType(SelectableText),
        );
        final rootSpan = richText.textSpan!;
        final styles = <TextStyle>[];
        void collect(InlineSpan span) {
          if (span is TextSpan) {
            if (span.style != null) styles.add(span.style!);
            for (final c in span.children ?? const <InlineSpan>[]) {
              collect(c);
            }
          }
        }

        collect(rootSpan);
        expect(styles, isNotEmpty);
        for (final s in styles) {
          expect(s.fontFamily, isNot(contains('JetBrainsMono')));
          if (s.fontFamily != null) {
            expect(s.fontFamily, 'Inter');
          }
          if (s.fontFeatures != null) {
            expect(
              s.fontFeatures,
              contains(const FontFeature.tabularFigures()),
            );
          }
        }
      },
    );
  });

  group('Phase 3 Primitives & NavigationCoordinator', () {
    testWidgets(
      'UiLottie renders fallback icon under MediaQuery.disableAnimations and settles immediately',
      (tester) async {
        await tester.pumpWidget(
          _themedApp(
            mediaQuery: const MediaQueryData(disableAnimations: true),
            child: const UiLottie(
              asset: 'assets/lottie/missing_test_asset.json',
              fallbackIcon: 'sparkles',
              semanticsLabel: 'Thinking animation',
            ),
          ),
        );
        await tester.pumpAndSettle();

        expect(find.bySemanticsLabel('Thinking animation'), findsOneWidget);
        expect(find.byType(Icon), findsOneWidget);
      },
    );

    test('NavigationCoordinator enforces maxDepth=64, back/forward, departure guard, and os.nav.* signals', () async {
      final arrived = <String>[];
      String? splitSummary;
      String? focusedWindow;
      var blockDeparture = false;

      final nav = NavigationCoordinator(
        maxDepth: 64,
        onNavigate: (entry) async => arrived.add(entry.targetUri),
        onDepartureGuard: (_, _, {required force}) async =>
            force || !blockDeparture,
        onOpenInSplit: (l, r, ratio) async => splitSummary = '$l|$r|$ratio',
        onFocusWindow: (w) async => focusedWindow = w,
      );

      for (var i = 0; i < 70; i++) {
        expect(await nav.navigateTo('app://page/$i'), isTrue);
      }
      expect(nav.entries.length, 64);
      expect(nav.current?.targetUri, 'app://page/69');
      expect(nav.entries.first.targetUri, 'app://page/6');
      expect(nav.canGoBack, isTrue);
      expect(nav.canGoForward, isFalse);

      expect(await nav.navigateBack(), isTrue);
      expect(nav.current?.targetUri, 'app://page/68');
      expect(nav.canGoForward, isTrue);

      blockDeparture = true;
      expect(await nav.navigateForward(), isFalse);
      expect(nav.current?.targetUri, 'app://page/68');

      expect(await nav.navigateForward(force: true), isTrue);
      expect(nav.current?.targetUri, 'app://page/69');

      blockDeparture = false;
      expect(await nav.handleSignal(NavigationCoordinator.osNavBack), isTrue);
      expect(nav.current?.targetUri, 'app://page/68');

      expect(
        await nav.handleSignal(NavigationCoordinator.osNavSplit, {
          'leftAppId': 'ino',
          'rightAppId': 'creator',
          'ratio': 0.45,
        }),
        isTrue,
      );
      expect(splitSummary, 'ino|creator|0.45');

      expect(
        await nav.handleSignal(NavigationCoordinator.osNavFocus, {
          'windowOrAppId': 'tasks',
        }),
        isTrue,
      );
      expect(focusedWindow, 'tasks');
    });

    testWidgets(
      'UiMasteryBadge renders all mastery states with tabular figures',
      (tester) async {
        await tester.pumpWidget(
          _themedApp(
            child: const Column(
              mainAxisSize: MainAxisSize.min,
              children: [
                UiMasteryBadge(
                  label: 'Mastered',
                  passRate: 0.96,
                  ece: 0.03,
                  state: 'mastered',
                  bddPassed: 12,
                  bddTotal: 12,
                ),
                UiMasteryBadge(
                  label: 'Inhibited',
                  passRate: 0.42,
                  ece: 0.18,
                  state: 'inhibited',
                  bddPassed: 3,
                  bddTotal: 10,
                ),
                UiMasteryBadge(
                  label: 'Evaluating',
                  passRate: 0.75,
                  ece: 0.08,
                  state: 'evaluating',
                  bddPassed: 6,
                  bddTotal: 8,
                ),
                UiMasteryBadge(label: 'Pending', state: 'pending'),
              ],
            ),
          ),
        );
        await tester.pumpAndSettle();

        expect(find.text('Mastered'), findsOneWidget);
        expect(find.text('pass@1 96%'), findsOneWidget);
        expect(find.text('ECE 0.03'), findsOneWidget);
        expect(find.text('BDD 12/12'), findsOneWidget);
        expect(find.text('Inhibited'), findsOneWidget);
        expect(find.text('Evaluating'), findsOneWidget);
        expect(find.text('Pending'), findsOneWidget);
      },
    );

    testWidgets(
      'UiVaultCustodyPrompt shows sealed/unlocked state, masked secret, and actions',
      (tester) async {
        var sealed = 0;
        var claimed = 0;
        await tester.pumpWidget(
          _themedApp(
            child: UiVaultCustodyPrompt(
              title: 'Seal OpenAI Key',
              description: 'Encrypted in your personal PIN vault.',
              secretName: 'OPENAI_API_KEY',
              isUnlocked: false,
              errorMessage: 'Unlock your PIN vault to store secrets.',
              onSeal: () => sealed++,
              onClaimPin: () => claimed++,
            ),
          ),
        );
        await tester.pumpAndSettle();

        expect(find.text('PIN vault sealed'), findsOneWidget);
        expect(find.text('OPENAI_API_KEY'), findsOneWidget);
        expect(find.text('secret://••••••••'), findsOneWidget);
        expect(
          find.text('Unlock your PIN vault to store secrets.'),
          findsOneWidget,
        );

        await tester.tap(find.text('Seal in vault'));
        await tester.tap(find.text('Unlock PIN vault'));
        await tester.pumpAndSettle();
        expect(sealed, 1);
        expect(claimed, 1);
      },
    );
  });

  group('Responsive viewport smoke tests (Light & Dark)', () {
    const viewports = <Size>[
      Size(1440, 900),
      Size(1024, 768),
      Size(800, 600),
      Size(390, 844),
      Size(420, 800), // <480px mobile breakpoint
    ];

    for (final mode in ['light', 'dark']) {
      for (final size in viewports) {
        testWidgets(
          'Composite Kit v2 surface fits at ${size.width.toInt()}x${size.height.toInt()} ($mode)',
          (tester) async {
            await tester.binding.setSurfaceSize(size);
            addTearDown(() => tester.binding.setSurfaceSize(null));

            final errors = <FlutterErrorDetails>[];
            final prev = FlutterError.onError;
            FlutterError.onError = errors.add;
            addTearDown(() => FlutterError.onError = prev);

            await tester.pumpWidget(
              _themedApp(
                theme: mode == 'dark'
                    ? UiTheme.dark('intochat')
                    : UiTheme.light('intochat'),
                child: SingleChildScrollView(
                  padding: const EdgeInsets.all(16),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      UiAdaptiveToolbar(
                        title: 'Marketplace & Skills',
                        subtitle: 'Verified neuro-symbolic skills',
                        actions: [
                          UiMixButton.preset(
                            label: 'Install',
                            onPressed: () {},
                          ),
                          UiMixButton.preset(
                            label: 'Inspect',
                            style: UiMixButtonStyle.secondary,
                            onPressed: () {},
                          ),
                          UiMixButton.preset(
                            label: 'Uninstall',
                            style: UiMixButtonStyle.danger,
                            onPressed: () {},
                          ),
                        ],
                      ),
                      const SizedBox(height: 12),
                      const UiMasteryBadge(
                        label: 'Mastered',
                        passRate: 0.96,
                        ece: 0.03,
                        state: 'mastered',
                        bddPassed: 8,
                        bddTotal: 8,
                      ),
                      const SizedBox(height: 12),
                      const UiCodeFeatureBlock(
                        title: 'skill.feature',
                        language: 'gherkin',
                        code: 'Feature: Smoke\n  Scenario: Check\n    Given a viewport\n    Then zero overflow',
                      ),
                      const SizedBox(height: 12),
                      UiVaultCustodyPrompt(
                        title: 'Vault custody',
                        description: 'Sealed local key',
                        secretName: 'DEMO_KEY',
                        isUnlocked: true,
                        onSeal: () {},
                      ),
                      const SizedBox(height: 12),
                      UiErrorBoundaryCard(
                        title: 'Transient notice',
                        message: 'Sample recoverable error boundary.',
                        onRetry: () {},
                      ),
                      const SizedBox(height: 12),
                      const UiLottie(
                        asset: '',
                        fallbackIcon: 'sparkles',
                        semanticsLabel: 'Ino idle',
                      ),
                    ],
                  ),
                ),
              ),
            );
            await tester.pumpAndSettle();

            expect(
              errors.where((e) => e.toString().contains('overflowed')),
              isEmpty,
              reason: 'No overflow at $size ($mode)',
            );
            expect(tester.takeException(), isNull);
          },
        );
      }
    }
  });

  group('Phase 6 targeted regression checks', () {
    test('NavigationCoordinator concurrent navigateBack and clear() respects epoch safety', () async {
      final guardGate = Completer<bool>();
      final arrived = <String>[];
      final nav = NavigationCoordinator(
        onNavigate: (entry) async => arrived.add(entry.targetUri),
        onDepartureGuard: (_, _, {required force}) => guardGate.future,
      );

      expect(await nav.navigateTo('app://a'), isTrue);
      expect(
        await nav.navigateTo('app://b', checkDepartureGuard: false),
        isTrue,
      );
      arrived.clear();

      final backFuture = nav.navigateBack();
      // While departure guard is awaiting, clear() bumps _epoch and resets stack.
      nav.clear();
      expect(nav.entries, isEmpty);
      expect(nav.currentIndex, -1);

      guardGate.complete(true);
      expect(await backFuture, isFalse);
      expect(nav.entries, isEmpty);
      expect(nav.currentIndex, -1);
      expect(arrived, isEmpty);
    });

    testWidgets(
      'UiLottie runtime disableAnimations toggle stops playback cleanly',
      (tester) async {
        await tester.pumpWidget(
          _themedApp(
            mediaQuery: const MediaQueryData(disableAnimations: false),
            child: const UiLottie(
              asset: 'assets/lottie/ino_thinking.json',
              fallbackIcon: 'sparkles',
              semanticsLabel: 'Ino thinking',
            ),
          ),
        );
        await tester.pump(const Duration(milliseconds: 50));

        await tester.pumpWidget(
          _themedApp(
            mediaQuery: const MediaQueryData(disableAnimations: true),
            child: const UiLottie(
              asset: 'assets/lottie/ino_thinking.json',
              fallbackIcon: 'sparkles',
              semanticsLabel: 'Ino thinking',
            ),
          ),
        );
        await tester.pumpAndSettle();

        expect(find.bySemanticsLabel('Ino thinking'), findsOneWidget);
        expect(find.byType(Icon), findsOneWidget);
      },
    );

    testWidgets(
      'UiAdaptiveToolbar and OverflowSafeActionRow spill into More at 390x844 and 320px with StatusWord/TagPill pills',
      (tester) async {
        for (final size in const [Size(390, 844), Size(320, 640)]) {
          await tester.binding.setSurfaceSize(size);
          final errors = <FlutterErrorDetails>[];
          final prev = FlutterError.onError;
          FlutterError.onError = errors.add;
          try {
            var uninstalled = 0;
            await tester.pumpWidget(
              _themedApp(
                child: Padding(
                  padding: const EdgeInsets.all(12),
                  child: Column(
                    mainAxisSize: MainAxisSize.min,
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      UiAdaptiveToolbar(
                        title: 'Senior C# DDD Architect',
                        subtitle: 'Verified skill bundle',
                        maxVisibleActions: 2,
                        actions: [
                          const UiStatusWord(
                            tone: UiNodeTone.done,
                            label: 'Mastered',
                          ),
                          const UiBadge(
                            label: 'v1.0.0',
                            tone: UiBadgeTone.neutral,
                          ),
                          UiMixButton.preset(
                            label: 'Install',
                            onPressed: () {},
                          ),
                          UiMixButton.preset(
                            label: 'Inspect',
                            style: UiMixButtonStyle.secondary,
                            onPressed: () {},
                          ),
                          UiMixButton.preset(
                            label: 'Uninstall',
                            style: UiMixButtonStyle.danger,
                            onPressed: () => uninstalled++,
                          ),
                        ],
                      ),
                    ],
                  ),
                ),
              ),
            );
            await tester.pumpAndSettle();

            expect(
              errors.where((e) => e.toString().contains('overflowed')),
              isEmpty,
              reason: 'Zero overflow at $size',
            );

            final inlineUninstall = find.text('Uninstall');
            if (inlineUninstall.evaluate().isNotEmpty) {
              await tester.tap(inlineUninstall.first);
            } else {
              final more = find.byKey(
                const ValueKey('action-row-overflow-menu'),
              );
              expect(more, findsOneWidget);
              await tester.tap(more);
              await tester.pumpAndSettle();
              expect(find.text('Uninstall'), findsOneWidget);
              await tester.tap(find.text('Uninstall').last);
            }
            await tester.pumpAndSettle();
            expect(uninstalled, 1);
          } finally {
            FlutterError.onError = prev;
          }
        }
        await tester.binding.setSurfaceSize(null);
      },
    );

    testWidgets(
      'ChatThreadView renders at 320px and 390px with active voice recording and Needs your response without overflow',
      (tester) async {
        final tempDir = Directory.systemTemp.createTempSync('chat_voice_reg_');
        addTearDown(() {
          if (tempDir.existsSync()) tempDir.deleteSync(recursive: true);
        });
        const recordChannel = MethodChannel('com.llfbandit.record/messages');
        const pathChannel = MethodChannel('plugins.flutter.io/path_provider');
        final messenger =
            TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger;
        final recorderChannels = <MethodChannel>[];
        final recordCalls = <String>[];
        String? recordingPath;

        Future<Object?> handleRecordCall(MethodCall call) async {
          recordCalls.add(call.method);
          final args = call.arguments is Map
              ? Map<Object?, Object?>.from(call.arguments as Map)
              : const <Object?, Object?>{};
          switch (call.method) {
            case 'create':
              final id = args['recorderId']?.toString();
              if (id != null && id.isNotEmpty) {
                final ch = MethodChannel('com.llfbandit.record/events/$id');
                recorderChannels.add(ch);
                messenger.setMockMethodCallHandler(ch, (_) async => null);
              }
              return null;
            case 'hasPermission':
            case 'isEncoderSupported':
              return true;
            case 'start':
              recordingPath = args['path'] as String;
              File(recordingPath!).writeAsBytesSync(const [1, 2, 3, 4]);
              return null;
            case 'cancel':
            case 'dispose':
              return null;
            case 'stop':
              return recordingPath;
          }
          return null;
        }

        messenger.setMockMethodCallHandler(pathChannel, (call) async {
          return call.method == 'getTemporaryDirectory' ? tempDir.path : null;
        });
        messenger.setMockMethodCallHandler(recordChannel, handleRecordCall);
        addTearDown(() {
          for (final ch in recorderChannels) {
            messenger.setMockMethodCallHandler(ch, null);
          }
          messenger.setMockMethodCallHandler(recordChannel, null);
          messenger.setMockMethodCallHandler(pathChannel, null);
        });

        final signalCtrl = StreamController<Map<String, dynamic>>.broadcast();
        addTearDown(signalCtrl.close);
        final session = BrainSessionController(
          brainId: 'owner',
          watchSignal: (_, _, _) => signalCtrl.stream,
          callNeuron: (_, _, method, _) async {
            switch (method) {
              case 'GetShelf':
                return {
                  'activeThreadId': 'main',
                  'favourites': [
                    {
                      'id': 'main',
                      'title': 'Ino',
                      'kind': 'DirectAssistant',
                      'trustPosture': 'OwnerTrusted',
                      'isPinned': true,
                      'isFavourite': true,
                      'isMain': true,
                      'canCall': true,
                    },
                  ],
                  'pinned': const [],
                  'today': const [],
                  'friendsAndRooms': const [],
                  'archived': const [],
                  'models': {
                    'defaultModelId': 'openai/gpt-5',
                    'options': const [],
                  },
                };
              case 'GetThread':
                return {
                  'thread': {
                    'id': 'main',
                    'title': 'Ino',
                    'kind': 'DirectAssistant',
                    'trustPosture': 'OwnerTrusted',
                    'isMain': true,
                    'canCall': true,
                  },
                  'entries': [
                    {
                      'id': 'e1',
                      'author': 'assistant',
                      'authorDisplayName': 'Ino',
                      'text': 'Confirm deployment target?',
                      'timestamp': '2026-12-17T07:00:00Z',
                    },
                  ],
                  'revision': 1,
                  'blocked': true,
                  'canCall': true,
                };
              default:
                return const {};
            }
          },
        );
        final chatClient = BrainChatWorkspaceClient(session: session);
        final ctrl = ChatWorkspaceController(
          client: chatClient,
          initialThreadId: 'main',
          enablePresenceHeartbeat: false,
        );
        final callCoord = ChatCallCoordinator(session: session);
        addTearDown(() {
          ctrl.dispose();
          callCoord.dispose();
        });
        await ctrl.initialize();

        for (final size in const [Size(320, 640), Size(390, 844)]) {
          await tester.binding.setSurfaceSize(size);
          final errors = <FlutterErrorDetails>[];
          final prev = FlutterError.onError;
          FlutterError.onError = errors.add;
          try {
            await tester.pumpWidget(
              _themedApp(
                child: ChatThreadView(
                  key: ValueKey('chat-thread-$size'),
                  controller: ctrl,
                  callCoordinator: callCoord,
                  showSidebarToggle: true,
                  onToggleSidebar: () {},
                  onRenameThread: (_) {},
                  session: session,
                  transcribeAudio: (_, _) async => 'voice draft',
                ),
              ),
            );
            await tester.pumpAndSettle();

            expect(
              find.byKey(const ValueKey('chat-header-needs-response')),
              findsOneWidget,
            );

            // Switch from DockedPromptComposer to the chat composer so both
            // PromptWaitingBanner ('Needs your response') and the active voice
            // recorder render together at 320px/390px.
            final chatAboutThis = find.text('Chat about this');
            if (chatAboutThis.evaluate().isNotEmpty) {
              await tester.tap(chatAboutThis);
              await tester.pumpAndSettle();
            }

            // Activate voice recording so timer + cancel + stop icons all render at 320px/390px.
            await tester.tap(find.byKey(const Key('workspace_voice')));
            for (var i = 0; i < 100; i++) {
              await tester.pump();
              if (find.byIcon(LucideIcons.circleStop).evaluate().isNotEmpty) {
                break;
              }
              await tester.runAsync(
                () => Future<void>.delayed(const Duration(milliseconds: 10)),
              );
            }
            await tester.pump();
            final snackTexts = tester
                .widgetList<Text>(
                  find.descendant(
                    of: find.byType(SnackBar),
                    matching: find.byType(Text),
                  ),
                )
                .map((t) => t.data)
                .toList();
            expect(
              find.byIcon(LucideIcons.circleStop),
              findsOneWidget,
              reason:
                  'size=$size recordCalls=$recordCalls snack=$snackTexts errors=$errors',
            );

            expect(
              errors.where((e) => e.toString().contains('overflowed')),
              isEmpty,
              reason:
                  'ChatThreadView must not overflow at $size during active voice recording',
            );

            // Cancel recording cleanly before next viewport pass.
            final cancelBtn = find.byTooltip('Cancel recording');
            if (cancelBtn.evaluate().isNotEmpty) {
              await tester.tap(cancelBtn);
              for (var i = 0; i < 50; i++) {
                await tester.pump();
                if (find.byIcon(LucideIcons.mic).evaluate().isNotEmpty) {
                  break;
                }
                await tester.runAsync(
                  () => Future<void>.delayed(const Duration(milliseconds: 10)),
                );
              }
            }
          } finally {
            FlutterError.onError = prev;
          }
        }
        await tester.pumpWidget(const SizedBox.shrink());
        await tester.pump();
        await tester.runAsync(
          () => Future<void>.delayed(const Duration(milliseconds: 20)),
        );
        await tester.pump();
        await tester.binding.setSurfaceSize(null);
      },
    );

    testWidgets(
      'EmbeddedBrowser rejects file://, javascript:, data:, and unix:// URIs',
      (tester) async {
        var envStarted = false;
        debugBrowserPlatformSupported = true;
        environmentFactory = () async {
          envStarted = true;
          return 0;
        };
        addTearDown(() {
          debugBrowserPlatformSupported = null;
        });

        for (final blocked in const [
          'file:///E:/intochat/intochat/ui/index.html',
          'javascript:alert(1)',
          'data:text/html,<h1>blocked</h1>',
          'unix:///var/run/intochat.sock',
        ]) {
          await tester.pumpWidget(
            _themedApp(
              child: EmbeddedBrowser(
                key: ValueKey('blocked:$blocked'),
                uri: blocked,
                onConnect: null,
                onDisconnect: null,
              ),
            ),
          );
          await tester.pump();
          expect(
            find.text('Choose an HTTP or HTTPS page to display.'),
            findsOneWidget,
            reason: blocked,
          );
          expect(
            envStarted,
            isFalse,
            reason: 'Blocked URI $blocked must never initialize WebView2',
          );
        }
      },
    );
  });
}
