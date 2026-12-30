import 'dart:async';
import 'dart:convert';

import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:intochat_os_flutter_shell/runtime/transport/kernel_client.dart';
import 'package:intochat_os_flutter_shell/runtime/window/desktop_window_service.dart';
import 'package:intochat_os_flutter_shell/shell/intochat_app.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/theme/ic_tokens.dart';

void main() {
  test(
    'KernelClient.fetchDesktopProjection parses appearance fields',
    () async {
      final mockHttp = MockClient((req) async {
        if (req.url.path.endsWith('/apps/desktop/projection')) {
          return http.Response(
            jsonEncode({
              'themeMode': 'dark',
              'stylePreset': 'nordic-slate',
              'density': 'compact',
              'reducedMotion': true,
              'onboardingRequired': false,
              'companionMascotId': 'ino',
              'companionOrbEnabled': true,
              'tiles': <Object>[],
            }),
            200,
            headers: {'content-type': 'application/json'},
          );
        }
        return http.Response('{}', 200);
      });

      final client = KernelClient(
        baseUri: Uri.parse('http://127.0.0.1:5000'),
        autoAuthenticate: false,
        httpClient: mockHttp,
      );

      final projection = await client.fetchDesktopProjection();
      expect(projection.themeMode, 'dark');
      expect(projection.stylePreset, 'nordic-slate');
      expect(projection.density, 'compact');
      expect(projection.reducedMotion, isTrue);
    },
  );

  testWidgets(
    'IntoChatApp applies projected appearance on bootstrap and updates live on appearance-changed events',
    (tester) async {
      final sseStream = StreamController<List<int>>();
      final idleStreams = <StreamController<List<int>>>[];
      addTearDown(() async {
        if (!sseStream.isClosed) await sseStream.close();
        for (final c in idleStreams) {
          if (!c.isClosed) await c.close();
        }
      });

      final themeController = IcThemeController();
      addTearDown(themeController.dispose);

      final mockHttp = MockClient.streaming((req, _) async {
        final path = req.url.path;
        if (path.endsWith('/workspace/events')) {
          return http.StreamedResponse(
            sseStream.stream,
            200,
            headers: {'content-type': 'text/event-stream'},
          );
        }
        if (path.endsWith('/events') ||
            req.headers.entries.any(
              (e) =>
                  e.key.toLowerCase() == 'accept' &&
                  e.value.contains('text/event-stream'),
            )) {
          final idle = StreamController<List<int>>();
          idleStreams.add(idle);
          return http.StreamedResponse(
            idle.stream,
            200,
            headers: {'content-type': 'text/event-stream'},
          );
        }
        if (path.endsWith('/apps/desktop/projection')) {
          final payload = utf8.encode(
            jsonEncode({
              'themeMode': 'dark',
              'stylePreset': 'nordic-slate',
              'density': 'compact',
              'reducedMotion': true,
              'onboardingRequired': false,
              'companionMascotId': 'ino',
              'companionOrbEnabled': false,
              'tiles': <Object>[],
            }),
          );
          return http.StreamedResponse(
            Stream<List<int>>.value(payload),
            200,
            headers: {'content-type': 'application/json'},
          );
        }
        if (path.contains('/auth/')) {
          final payload = utf8.encode(
            jsonEncode({'ok': true, 'token': 'test'}),
          );
          return http.StreamedResponse(
            Stream<List<int>>.value(payload),
            200,
            headers: {'content-type': 'application/json'},
          );
        }
        final fallback = utf8.encode(
          jsonEncode({
            'title': 'test',
            'root': {'kind': 'text', 'value': 'ready'},
          }),
        );
        return http.StreamedResponse(
          Stream<List<int>>.value(fallback),
          200,
          headers: {'content-type': 'application/json'},
        );
      });

      final client = KernelClient(
        baseUri: Uri.parse('http://127.0.0.1:5000'),
        autoAuthenticate: false,
        httpClient: mockHttp,
      );

      await tester.pumpWidget(
        IntoChatApp(
          kernelClient: client,
          windowService: DesktopWindowService(),
          themeController: themeController,
          isCompanionOrbOverride: false,
          isConsoleOverride: false,
          isTrayOverride: false,
        ),
      );
      await tester.pump();
      await tester.pump();

      expect(themeController.mode, IcThemeMode.dark);
      expect(themeController.preset, 'nordic-slate');
      expect(themeController.density, IcDensityMode.compact);
      expect(themeController.reducedMotion, isTrue);

      final sseEvent =
          'event: appearance-changed\n'
          'data: ${jsonEncode({'themeMode': 'light', 'stylePreset': 'terracotta', 'density': 'spacious', 'reducedMotion': false})}\n\n';
      sseStream.add(utf8.encode(sseEvent));
      await tester.pump();
      await tester.pump();

      expect(themeController.mode, IcThemeMode.light);
      expect(themeController.preset, 'terracotta');
      expect(themeController.density, IcDensityMode.spacious);
      expect(themeController.reducedMotion, isFalse);

      await tester.pumpWidget(const SizedBox.shrink());
      await tester.pump();
      final flushEvent = utf8.encode('event: ping\ndata: {}\n\n');
      sseStream.add(flushEvent);
      for (final c in idleStreams) {
        c.add(flushEvent);
      }
      await tester.pump();
      await sseStream.close();
      for (final c in idleStreams) {
        await c.close();
      }
      await tester.pump();
    },
  );
}
