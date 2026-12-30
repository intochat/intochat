import 'dart:async';
import 'dart:convert';

import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:lottie/lottie.dart';

import 'package:intochat_os_flutter_shell/controls/feedback/ic_progress_bar.dart';
import 'package:intochat_os_flutter_shell/controls/feedback/ic_progress_ring.dart';
import 'package:intochat_os_flutter_shell/controls/media/ic_lottie.dart';
import 'package:intochat_os_flutter_shell/runtime/transport/kernel_client.dart';
import 'package:intochat_os_flutter_shell/shell/floating_companion_screen.dart';
import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';
import 'package:intochat_os_flutter_shell/shell/intochat_app.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/theme/ic_tokens.dart';

final class _StreamingWorkspaceClient extends http.BaseClient {
  _StreamingWorkspaceClient({
    required this.initialReducedMotion,
    this.onboardingRequired = false,
  });

  final bool initialReducedMotion;
  final bool onboardingRequired;
  final StreamController<List<int>> sseController =
      StreamController<List<int>>();
  final StreamController<List<int>> _idleStream =
      StreamController<List<int>>.broadcast();
  final Completer<void> sseConnected = Completer<void>();

  void pushSse(String event, Map<String, Object?> data, {String id = '1'}) {
    final frame = 'id: $id\nevent: $event\ndata: ${jsonEncode(data)}\n\n';
    sseController.add(utf8.encode(frame));
  }

  @override
  Future<http.StreamedResponse> send(http.BaseRequest request) async {
    final path = request.url.path;
    if (path == '/identity/session') {
      final body = jsonEncode({'brainId': 'local', 'principalId': 'p1'});
      return http.StreamedResponse(
        Stream.value(utf8.encode(body)),
        200,
        headers: {'content-type': 'application/json'},
      );
    }
    if (path.endsWith('/apps/desktop/projection')) {
      final body = jsonEncode({
        'reducedMotion': initialReducedMotion,
        'onboardingRequired': onboardingRequired,
        'companionMascotId': 'ino',
        'companionOrbEnabled': false,
        'tiles': <Object>[],
      });
      return http.StreamedResponse(
        Stream.value(utf8.encode(body)),
        200,
        headers: {'content-type': 'application/json'},
      );
    }
    if (path.endsWith('/workspace/events')) {
      if (!sseConnected.isCompleted) sseConnected.complete();
      return http.StreamedResponse(
        sseController.stream,
        200,
        headers: {'content-type': 'text/event-stream'},
      );
    }
    if (path.endsWith('/view')) {
      final body = jsonEncode({'title': 'Screen', 'body': null});
      return http.StreamedResponse(
        Stream.value(utf8.encode(body)),
        200,
        headers: {'content-type': 'application/json'},
      );
    }
    if (path.endsWith('/events')) {
      return http.StreamedResponse(
        _idleStream.stream,
        200,
        headers: {'content-type': 'text/event-stream'},
      );
    }
    return http.StreamedResponse(Stream.value(utf8.encode('{}')), 200);
  }

  @override
  void close() {
    unawaited(sseController.close());
    unawaited(_idleStream.close());
  }
}

void main() {
  group('IcRootApp OS reduced motion', () {
    testWidgets(
      'resolves IcMotion.reduced when MediaQuery.disableAnimations is true even when controller.reducedMotion is false',
      (tester) async {
        final controller = IcThemeController();
        expect(controller.reducedMotion, isFalse);

        IcMotion? observed;
        await tester.pumpWidget(
          MediaQuery(
            data: const MediaQueryData(disableAnimations: true),
            child: IcRootApp(
              themeController: controller,
              home: Builder(
                builder: (ctx) {
                  observed = IcTheme.of(ctx).motion;
                  return const SizedBox.shrink();
                },
              ),
            ),
          ),
        );

        expect(observed, isNotNull);
        expect(observed!.isReduced, isTrue);
        expect(observed, equals(IcMotion.reduced));
      },
    );

    testWidgets(
      'resolves IcMotion.reduced without a themeController when MediaQuery.disableAnimations is true',
      (tester) async {
        IcMotion? observed;
        await tester.pumpWidget(
          MediaQuery(
            data: const MediaQueryData(disableAnimations: true),
            child: IcRootApp(
              home: Builder(
                builder: (ctx) {
                  observed = IcTheme.of(ctx).motion;
                  return const SizedBox.shrink();
                },
              ),
            ),
          ),
        );

        expect(observed, equals(IcMotion.reduced));
      },
    );
  });

  group('KernelClient reduced motion transport', () {
    test('fetchDesktopProjection parses reducedMotion boolean', () async {
      final mockHttp = MockClient((req) async {
        if (req.url.path == '/identity/session') {
          return http.Response(jsonEncode({'brainId': 'local'}), 200);
        }
        return http.Response(
          jsonEncode({
            'reducedMotion': true,
            'onboardingRequired': false,
            'tiles': <Object>[],
          }),
          200,
        );
      });
      final client = KernelClient(
        baseUri: Uri.parse('http://localhost:5000'),
        httpClient: mockHttp,
      );
      addTearDown(client.dispose);

      final projection = await client.fetchDesktopProjection();
      expect(projection.reducedMotion, isTrue);
    });

    test('watchWorkspaceEvents preserves preferences-updated event type and reducedMotion payload', () async {
      final streaming = _StreamingWorkspaceClient(initialReducedMotion: false);
      final client = KernelClient(
        baseUri: Uri.parse('http://localhost:5000'),
        httpClient: streaming,
        autoAuthenticate: false,
      );
      addTearDown(() async {
        streaming.close();
        await client.dispose();
      });

      final events = <Map<String, dynamic>>[];
      final sub = client.watchWorkspaceEvents().listen(events.add);

      await streaming.sseConnected.future;
      streaming.pushSse('preferences-updated', {'reducedMotion': true});
      await Future<void>.delayed(const Duration(milliseconds: 20));
      unawaited(sub.cancel());
      streaming.close();

      expect(events, hasLength(1));
      expect(events.single['event'], 'preferences-updated');
      expect(events.single['reducedMotion'], isTrue);
    });
  });

  group('IntoChatApp multi-window reduced motion sync', () {
    testWidgets(
      'main window applies initial projection reducedMotion and live preferences-updated SSE',
      (tester) async {
        final streaming = _StreamingWorkspaceClient(initialReducedMotion: true);
        final client = KernelClient(
          baseUri: Uri.parse('http://localhost:5000'),
          httpClient: streaming,
        );
        final themeController = IcThemeController();
        addTearDown(() async {
          await client.dispose();
          themeController.dispose();
        });

        await tester.pumpWidget(
          IntoChatApp(kernelClient: client, themeController: themeController),
        );
        await streaming.sseConnected.future;
        await tester.pump();
        expect(themeController.reducedMotion, isTrue);

        streaming.pushSse('preferences-updated', {'reducedMotion': false});
        await tester.pump(const Duration(milliseconds: 20));
        expect(themeController.reducedMotion, isFalse);

        streaming.pushSse('preferences-updated', {'reducedMotion': true});
        await tester.pump(const Duration(milliseconds: 20));
        expect(themeController.reducedMotion, isTrue);

        await tester.pumpWidget(const SizedBox.shrink());
        await tester.pump();
      },
    );

    testWidgets(
      'pop-out window syncs initial and live preferences-updated SSE events',
      (tester) async {
        final streaming = _StreamingWorkspaceClient(
          initialReducedMotion: false,
        );
        final client = KernelClient(
          baseUri: Uri.parse('http://localhost:5000'),
          httpClient: streaming,
        );
        final themeController = IcThemeController();
        addTearDown(() async {
          await client.dispose();
          themeController.dispose();
        });

        await tester.pumpWidget(
          IntoChatApp(
            kernelClient: client,
            themeController: themeController,
            windowAppOverride: 'settings',
          ),
        );
        await streaming.sseConnected.future;
        await tester.pump();
        expect(themeController.reducedMotion, isFalse);

        streaming.pushSse('preferences-updated', {'reducedMotion': true});
        await tester.pump(const Duration(milliseconds: 20));
        expect(themeController.reducedMotion, isTrue);

        await tester.pumpWidget(const SizedBox.shrink());
        await tester.pump();
      },
    );

    testWidgets(
      'orb window syncs initial and live reducedMotion without triggering onboarding',
      (tester) async {
        final streaming = _StreamingWorkspaceClient(
          initialReducedMotion: true,
          onboardingRequired: true,
        );
        final client = KernelClient(
          baseUri: Uri.parse('http://localhost:5000'),
          httpClient: streaming,
        );
        final themeController = IcThemeController();
        addTearDown(() async {
          await client.dispose();
          themeController.dispose();
        });

        await tester.pumpWidget(
          IntoChatApp(
            kernelClient: client,
            themeController: themeController,
            isCompanionOrbOverride: true,
          ),
        );
        await streaming.sseConnected.future;
        await tester.pump();

        expect(find.byType(FloatingCompanionScreen), findsOneWidget);
        expect(themeController.reducedMotion, isTrue);

        streaming.pushSse('preferences-updated', {'reducedMotion': false});
        await tester.pump(const Duration(milliseconds: 20));
        expect(themeController.reducedMotion, isFalse);

        await tester.pumpWidget(const SizedBox.shrink());
        await tester.pump();
      },
    );
  });

  group('Shared controls WCAG 2.2 SC 2.2.2 compliance', () {
    testWidgets(
      'IcLottie loops under standard motion and holds frame 0 under reduced motion on load and live updates',
      (tester) async {
        IcLottie.debugAllowAnimationInTests = true;
        final controller = IcThemeController();
        try {
          await tester.pumpWidget(
            IcRootApp(
              themeController: controller,
              home: const Center(
                child: IcLottie(
                  asset: 'assets/lottie/welcome_intochat.lottie',
                  width: 120,
                  height: 64,
                  markerName: 'cursor_blink',
                  loop: true,
                  semanticsLabel: 'Welcome mascot',
                ),
              ),
            ),
          );
          await tester.runAsync(
            () => Future<void>.delayed(const Duration(milliseconds: 120)),
          );
          await tester.pump();
          await tester.pump(const Duration(milliseconds: 100));

          final lottieWidget = tester.widget<Lottie>(find.byType(Lottie));
          final anim = lottieWidget.controller! as AnimationController;
          expect(anim.isAnimating, isTrue);

          controller.setReducedMotion(true);
          await tester.pump();
          expect(anim.isAnimating, isFalse);
          expect(anim.value, 0.0);

          await tester.pump(const Duration(milliseconds: 300));
          expect(anim.isAnimating, isFalse);
          expect(anim.value, 0.0);
        } finally {
          IcLottie.debugAllowAnimationInTests = false;
          controller.dispose();
        }
      },
    );

    testWidgets(
      'IcProgressBar stops indeterminate animation under reduced motion and keeps status label semantics',
      (tester) async {
        final semantics = tester.ensureSemantics();
        final controller = IcThemeController()..setReducedMotion(true);
        try {
          await tester.pumpWidget(
            IcRootApp(
              themeController: controller,
              home: const Center(
                child: SizedBox(
                  width: 240,
                  child: Column(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      IcProgressBar(label: 'Syncing...'),
                      IcProgressBar(label: 'Indexing...', showLabel: false),
                    ],
                  ),
                ),
              ),
            ),
          );
          await tester.pump();

          expect(find.text('Syncing...'), findsOneWidget);
          expect(find.bySemanticsLabel('Indexing...'), findsOneWidget);

          final builders = tester.widgetList<AnimatedBuilder>(
            find.descendant(
              of: find.byType(IcProgressBar),
              matching: find.byType(AnimatedBuilder),
            ),
          );
          for (final b in builders) {
            final anim = b.listenable as AnimationController;
            expect(anim.isAnimating, isFalse);
            expect(anim.value, 0.0);
          }
        } finally {
          semantics.dispose();
          controller.dispose();
        }
      },
    );

    testWidgets(
      'IcProgressRing stops indeterminate animation under reduced motion and retains readable status semantics',
      (tester) async {
        final semantics = tester.ensureSemantics();
        final controller = IcThemeController()..setReducedMotion(true);
        try {
          await tester.pumpWidget(
            IcRootApp(
              themeController: controller,
              home: const Center(
                child: IcProgressRing(semanticsLabel: 'Syncing workspace'),
              ),
            ),
          );
          await tester.pump();

          expect(find.bySemanticsLabel('Syncing workspace'), findsOneWidget);

          final builder = tester.widget<AnimatedBuilder>(
            find.descendant(
              of: find.byType(IcProgressRing),
              matching: find.byType(AnimatedBuilder),
            ),
          );
          final anim = builder.listenable as AnimationController;
          expect(anim.isAnimating, isFalse);
          expect(anim.value, 0.0);
        } finally {
          semantics.dispose();
          controller.dispose();
        }
      },
    );
  });
}
