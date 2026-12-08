import 'dart:convert';
import 'dart:io';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:intochat_os_flutter_shell/desktop/guest_status_pill.dart';
import 'package:intochat_os_flutter_shell/desktop/live_desktop_shell.dart';
import 'package:intochat_os_flutter_shell/desktop/os_bar.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

void main() {
  group('formatGuestRemaining', () {
    test('formats fallback, hours, minutes, and expiring lifetimes', () {
      expect(formatGuestRemaining(null), '24h');
      expect(formatGuestRemaining(const Duration(hours: 24)), '24h');
      expect(
        formatGuestRemaining(const Duration(hours: 11, minutes: 45)),
        '11h 45m',
      );
      expect(formatGuestRemaining(const Duration(hours: 3)), '3h');
      expect(formatGuestRemaining(const Duration(minutes: 42)), '42m');
      expect(formatGuestRemaining(const Duration(seconds: 15)), '1m');
      expect(formatGuestRemaining(Duration.zero), 'Expiring');
      expect(formatGuestRemaining(const Duration(minutes: -5)), 'Expiring');
    });
  });

  group('IntoChatOSUiClient guest session detection', () {
    Future<IntoChatOSUiClient> clientWithSession(
      Map<String, dynamic> payload,
    ) async {
      final mock = MockClient((request) async {
        if (request.url.path == '/identity/session') {
          return http.Response(jsonEncode(payload), 200);
        }
        return http.Response('', 404);
      });
      final client = IntoChatOSUiClient(
        baseUri: Uri.parse('http://localhost:5000'),
        httpClient: mock,
      );
      await client.readSession();
      return client;
    }

    test('regular member session is not a guest session', () async {
      final client = await clientWithSession({
        'principalId': 'alice',
        'accountId': 'alice',
        'brainId': 'brain-1',
        'appId': null,
      });
      expect(client.isGuestSession, isFalse);
      expect(client.guestRemaining, isNull);
    });

    test('detects guest via appId=guest', () async {
      final client = await clientWithSession({
        'principalId': 'visitor-1',
        'accountId': 'visitor-1',
        'brainId': 'visitor-1',
        'appId': 'guest',
      });
      expect(client.isGuestSession, isTrue);
    });

    test('detects guest via try- prefix', () async {
      final client = await clientWithSession({
        'principalId': 'try-0123456789abcdef',
        'accountId': 'try-0123456789abcdef',
        'brainId': 'try-0123456789abcdef',
      });
      expect(client.isGuestSession, isTrue);
    });

    test('detects nested residency.isEphemeral and residency.ttlSeconds from kernel wire format', () async {
      final client = await clientWithSession({
        'principalId': 'try-9988776655443322',
        'accountId': 'try-9988776655443322',
        'brainId': 'try-9988776655443322',
        'appId': 'guest',
        'residency': {
          'isEphemeral': true,
          'ttlSeconds': 43200,
          'remainingTurns': 50,
        },
      });
      expect(client.isGuestSession, isTrue);
      expect(client.isEphemeralSession, isTrue);
      expect(client.guestRemaining, isNotNull);
      expect(client.guestRemaining!.inHours, greaterThanOrEqualTo(11));
    });

    test('detects explicit isEphemeral flag and parses expiresAt', () async {
      final future = DateTime.now().toUtc().add(const Duration(hours: 6));
      final client = await clientWithSession({
        'principalId': 'ephemeral-user',
        'accountId': 'ephemeral-user',
        'brainId': 'temp-brain',
        'isEphemeral': true,
        'expiresAt': future.toIso8601String(),
      });
      expect(client.isGuestSession, isTrue);
      expect(client.guestRemaining, isNotNull);
      expect(client.guestRemaining!.inHours, greaterThanOrEqualTo(5));
    });

    test('claimed in-place try- brain with durable ext- principal and residency.isEphemeral=false is NOT a guest session', () async {
      final client = await clientWithSession({
        'principalId': 'ext-89abcdef0123456789abcdef01234567',
        'accountId': '4f3c1e20-1234-4abc-8def-112233445566',
        'brainId': 'try-0123456789abcdef0123456789abcdef',
        'appId': null,
        'displayName': 'Alice Smith',
        'email': 'alice@example.com',
        'avatarUrl': 'https://lh3.googleusercontent.com/a/alice',
        'amr': 'google',
        'idp': 'intochat-cloud',
        'topology': 'cloud',
        'residency': {
          'isEphemeral': false,
          'ttlSeconds': null,
          'remainingTurns': null,
          'memoryUsedBytes': 4096,
          'ownerPrincipalId': 'ext-89abcdef0123456789abcdef01234567',
        },
      });
      expect(client.isGuestSession, isFalse);
      expect(client.isEphemeralSession, isFalse);
      expect(client.guestRemaining, isNull);
      expect(client.displayName, 'Alice Smith');
      expect(client.email, 'alice@example.com');
      expect(client.avatarUrl, 'https://lh3.googleusercontent.com/a/alice');
      expect(client.authMethod, 'google');
      expect(client.topology, 'cloud');
    });
  });

  group('GuestStatusPill widget', () {
    Widget wrap(Widget child, {bool dark = false}) => MaterialApp(
      theme: dark ? UiTheme.dark('warm-paper') : UiTheme.light('warm-paper'),
      home: Scaffold(body: Center(child: child)),
    );

    testWidgets(
      'renders default 24h status and Save My Brain without a download action',
      (tester) async {
        var saveTapped = false;

        await tester.pumpWidget(
          wrap(GuestStatusPill(onSaveBrain: () => saveTapped = true)),
        );

        expect(find.byKey(const ValueKey('guest-status-pill')), findsOneWidget);
        expect(find.text('Guest Brain · Temp RAM · 24h'), findsOneWidget);
        expect(find.text('Save My Brain →'), findsOneWidget);
        expect(find.textContaining('Download'), findsNothing);

        await tester.tap(find.byKey(const ValueKey('guest-pill-save-brain')));
        await tester.pump();
        expect(saveTapped, isTrue);
      },
    );

    testWidgets(
      'displays remaining time and fits narrow mobile viewport in dark mode',
      (tester) async {
        await tester.binding.setSurfaceSize(const Size(360, 640));
        addTearDown(() => tester.binding.setSurfaceSize(null));

        await tester.pumpWidget(
          wrap(
            GuestStatusPill(
              remaining: const Duration(hours: 11, minutes: 30),
              onSaveBrain: () {},
            ),
            dark: true,
          ),
        );

        expect(find.text('Guest Brain · Temp RAM · 11h 30m'), findsOneWidget);
        expect(tester.takeException(), isNull);
      },
    );
  });

  group('DownloadAppModal widget', () {
    testWidgets(
      'renders all 5 platforms, fires release asset & /download hub links, and closes',
      (tester) async {
        await tester.binding.setSurfaceSize(const Size(1200, 860));
        addTearDown(() => tester.binding.setSurfaceSize(null));

        final opened = <Uri>[];
        var closed = false;

        await tester.pumpWidget(
          MaterialApp(
            theme: UiTheme.light('warm-paper'),
            home: Scaffold(
              body: DownloadAppModal(
                onClose: () => closed = true,
                onOpenUrl: opened.add,
                downloadHubUri: Uri.parse('https://os.intochat.dev/download'),
              ),
            ),
          ),
        );

        expect(
          find.byKey(const ValueKey('download-app-modal')),
          findsOneWidget,
        );
        expect(
          find.byKey(const ValueKey('download-platform-windows')),
          findsOneWidget,
        );
        expect(
          find.byKey(const ValueKey('download-platform-macos')),
          findsOneWidget,
        );
        expect(
          find.byKey(const ValueKey('download-platform-linux')),
          findsOneWidget,
        );
        expect(
          find.byKey(const ValueKey('download-platform-android')),
          findsOneWidget,
        );
        expect(
          find.byKey(const ValueKey('download-platform-ios')),
          findsOneWidget,
        );

        await tester.tap(
          find.byKey(
            const ValueKey('download-asset-IntoChat-Setup-win-x64.exe'),
          ),
        );
        await tester.pump();
        expect(
          opened.last.toString(),
          'https://github.com/intochat/intochat/releases/latest/download/IntoChat-Setup-win-x64.exe',
        );

        await tester.tap(find.byKey(const ValueKey('download-modal-open-hub')));
        await tester.pump();
        expect(opened.last.toString(), 'https://os.intochat.dev/download');

        await tester.tap(find.byKey(const ValueKey('download-modal-close')));
        await tester.pump();
        expect(closed, isTrue);
      },
    );
  });

  group('LiveDesktopShell guest pill integration', () {
    Widget buildShell({
      required BrainSessionController session,
      bool isGuest = false,
      bool isEphemeral = false,
      Duration? guestRemaining,
      VoidCallback? onSaveBrain,
    }) {
      return BrainSessionScope(
        controller: session,
        child: MaterialApp(
          theme: UiTheme.light('warm-paper'),
          home: Scaffold(
            body: LiveDesktopShell(
              stylePreset: IcStylePreset.warmPaper,
              barLayout: BarLayout.floatingGlass,
              paletteOpen: false,
              onTogglePalette: () {},
              onSelectPreset: (_) {},
              onCycleBarLayout: () {},
              isGuest: isGuest,
              isEphemeral: isEphemeral,
              guestRemaining: guestRemaining,
              onSaveBrain: onSaveBrain,
            ),
          ),
        ),
      );
    }

    BrainSessionController makeSession(String brain) => BrainSessionController(
      brainId: brain,
      loadProjection: (_) async => DesktopShellProjection(
        windows: [
          DesktopWindowProjection(
            id: 'w-1',
            appId: 'ino',
            title: 'Ino',
            viewportUri: '$brain/apps/desktop/window/w-1',
            tabs: const [
              DesktopTabProjection(
                id: 'w-1/0',
                appId: 'ino',
                title: 'Ino',
                selected: true,
              ),
            ],
            activeTabId: 'w-1/0',
            isPinned: true,
            isFavourite: false,
          ),
        ],
        focusedViewId: 'w-1/0',
        pins: const ['ino'],
        tiles: const [
          DesktopAppTile(
            id: 'ino',
            title: 'Ino',
            icon: 'ino',
            category: 'Core',
            dock: 1,
          ),
        ],
        openWidgets: const [],
      ),
      loadNode: (kind, name) async {
        if (kind == 'viewport') {
          return ViewportPayload(
            revision: 1,
            root: UiViewRef(kind: 'view', name: '$brain/apps/ino/view'),
          );
        }
        return PublishedViewPayload.fromJson({
          'generation': 1,
          'view': {
            'title': name,
            'root': {'kind': 'text', 'value': 'Viewport: $name'},
          },
        });
      },
      watchNode: (_, _) => const Stream.empty(),
      onAction: (_) async => null,
      onActivate: (_) {},
      knowsApp: (app) => app == 'ino',
    );

    testWidgets(
      'docks GuestStatusPill into the OS bar for guest sessions and triggers Save My Brain',
      (tester) async {
        await tester.binding.setSurfaceSize(const Size(1440, 900));
        addTearDown(() => tester.binding.setSurfaceSize(null));

        final session = makeSession('try-guest-1');
        addTearDown(session.dispose);

        var saveClicked = false;
        await tester.pumpWidget(
          buildShell(
            session: session,
            isGuest: true,
            guestRemaining: const Duration(hours: 23, minutes: 59),
            onSaveBrain: () => saveClicked = true,
          ),
        );
        await tester.pump();
        await tester.pump(const Duration(milliseconds: 50));

        expect(find.byType(GuestStatusPill), findsOneWidget);
        expect(find.text('Guest Brain · Temp RAM · 23h 59m'), findsOneWidget);

        expect(
          find.descendant(
            of: find.byType(OsBar),
            matching: find.byType(GuestStatusPill),
          ),
          findsOneWidget,
        );

        await tester.tap(find.byKey(const ValueKey('guest-pill-save-brain')));
        await tester.pump();
        expect(saveClicked, isTrue);
        expect(find.textContaining('Download App'), findsNothing);
      },
    );

    testWidgets('hides GuestStatusPill for non-guest sessions', (tester) async {
      await tester.binding.setSurfaceSize(const Size(1440, 900));
      addTearDown(() => tester.binding.setSurfaceSize(null));

      final session = makeSession('brain-1');
      addTearDown(session.dispose);

      await tester.pumpWidget(buildShell(session: session, isGuest: false));
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 50));

      expect(find.byType(GuestStatusPill), findsNothing);
      expect(find.byType(DownloadAppModal), findsNothing);
    });

    testWidgets(
      'hides GuestStatusPill for an in-place claimed try- brain when isGuest is false',
      (tester) async {
        await tester.binding.setSurfaceSize(const Size(1440, 900));
        addTearDown(() => tester.binding.setSurfaceSize(null));

        final session = makeSession('try-0123456789abcdef0123456789abcdef');
        addTearDown(session.dispose);

        await tester.pumpWidget(buildShell(session: session, isGuest: false));
        await tester.pump();
        await tester.pump(const Duration(milliseconds: 50));

        expect(find.byType(GuestStatusPill), findsNothing);
      },
    );
  });

  group('iOS & Mobile Web-Clip PWA assets', () {
    test('web/manifest.json declares standalone display, warm tokens, and existing icons', () {
      final manifestFile = File('web/manifest.json');
      expect(manifestFile.existsSync(), isTrue);
      final manifest =
          jsonDecode(manifestFile.readAsStringSync()) as Map<String, dynamic>;

      expect(manifest['display'], 'standalone');
      expect(manifest['background_color'], '#FBFAF7');
      expect(manifest['theme_color'], '#FBFAF7');

      final icons = (manifest['icons'] as List<dynamic>)
          .cast<Map<String, dynamic>>();
      expect(icons.length, greaterThanOrEqualTo(4));
      for (final icon in icons) {
        final src = icon['src'] as String;
        expect(
          File('web/$src').existsSync(),
          isTrue,
          reason: 'Expected icon web/$src to exist',
        );
      }
    });

    test('web/index.html configures iOS & Android PWA meta tags and light/dark theme colors', () {
      final indexFile = File('web/index.html');
      expect(indexFile.existsSync(), isTrue);
      final html = indexFile.readAsStringSync();

      expect(
        html,
        contains('<meta name="apple-mobile-web-app-capable" content="yes">'),
      );
      expect(
        html,
        contains('<meta name="mobile-web-app-capable" content="yes">'),
      );
      expect(
        html,
        contains(
          '<meta name="apple-mobile-web-app-status-bar-style" content="black-translucent">',
        ),
      );
      expect(html, contains('viewport-fit=cover'));
      expect(html, contains('rel="apple-touch-icon"'));
      expect(html, contains('href="icons/Icon-192.png"'));
      expect(
        html,
        contains(
          '<meta name="theme-color" content="#FBFAF7" media="(prefers-color-scheme: light)">',
        ),
      );
      expect(
        html,
        contains(
          '<meta name="theme-color" content="#17140F" media="(prefers-color-scheme: dark)">',
        ),
      );
    });
  });
}
