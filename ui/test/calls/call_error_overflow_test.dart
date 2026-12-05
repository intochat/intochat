import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/src/calls/call_api.dart';
import 'package:intochat_os_flutter_shell/src/calls/call_overlay_shell.dart';
import 'package:intochat_os_flutter_shell/src/calls/livekit_call_controller.dart';
import 'package:intochat_os_flutter_shell/src/calls/video_call_view.dart';

String _build4KbServer500StackTrace() {
  final buffer = StringBuffer()
    ..writeln(
      "System.UnauthorizedAccessException: Cross-brain security violation: Caller in brain 'owner' cannot invoke grain in brain 'system'.",
    );
  for (var i = 0; i < 36; i++) {
    buffer.writeln(
      '   at DigitalBrain.Runtime.Orleans.Hosting.OrleansNeuronDispatcher.InvokeFrame$i(ResolvedNeuronHost resolved, RuntimeInvocation call) in E:\\intochat\\intochat\\framework\\src\\DigitalBrain.Runtime.Orleans\\Hosting\\OrleansNeuronDispatcher.cs:line ${80 + i}',
    );
  }
  buffer
    ..writeln('--- End of stack trace from previous location ---')
    ..writeln(
      '   at Microsoft.AspNetCore.Diagnostics.DeveloperExceptionPageMiddlewareImpl.Invoke(HttpContext context)',
    )
    ..writeln()
    ..writeln('HEADERS')
    ..writeln('=======')
    ..writeln('Host: localhost:5310')
    ..writeln('User-Agent: Dart/3.13 (dart:io)')
    ..writeln('Content-Type: application/json')
    ..writeln(
      'x-intochat-presence: A-48pJSkHemtcgho26XU3z2cG22X0hWOpknOiqUMMC0',
    );
  return buffer.toString();
}

ConversationNode _buildConversationNode() => const ConversationNode(
  key: 'conversation',
  messages: [
    MessageNode(
      id: 'm1',
      role: 'user',
      text: 'Hi, can you hear me?',
      status: 'done',
      model: null,
      modelLabel: null,
      providerIcon: null,
      retry: null,
      error: null,
      activities: null,
      cards: null,
      attachments: null,
      sender: null,
    ),
  ],
  composer: ComposerNode(
    key: 'composer',
    onSubmit: Command(target: '.', signal: 'send', args: null, props: null),
    placeholder: 'Message Ino…',
    enabled: true,
    activeModelLabel: 'GPT-5.4',
    activeProviderIcon: 'provider:openai',
    dictation: false,
    activeContextLabel: null,
    onClearContext: null,
  ),
  waiting: null,
  status: '',
  error: null,
  stop: null,
  empty: null,
  automationName: 'conv-main',
);

NodeContext _buildNodeContext() => NodeContext(
  view: 'owner/apps/ino/children/conversation',
  generation: 1,
  actNeuron: 'owner/apps/ino',
  send: (_) async => const {'delivered': true},
);

void main() {
  testWidgets(
    '4 KB HTTP 500 stack trace on video call start produces zero RenderFlex overflow at 640x420, shows plain copy, supports Details and Dismiss',
    (tester) async {
      tester.view.physicalSize = const Size(640, 420);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);

      final raw500 = _build4KbServer500StackTrace();
      expect(raw500.length, greaterThan(4000));

      final client = MockClient((request) async {
        if (request.url.path == '/ai/calls/start') {
          return http.Response(raw500, 500);
        }
        return http.Response('{}', 200);
      });
      final api = CallApi(
        baseUri: Uri.parse('http://localhost:5310'),
        client: client,
      );

      await tester.pumpWidget(
        MaterialApp(
          theme: UiTheme.intochat(Brightness.dark),
          home: Scaffold(
            body: ConversationView(
              node: _buildConversationNode(),
              ctx: _buildNodeContext(),
              title: 'Ino',
              presence: 'online',
              avatarKind: 'agent',
              conversationKey: 'conversations/main',
              callApi: api,
              activeModelId: 'gpt-5.4',
              models: const [
                ModelChoice(
                  id: 'gpt-5.4',
                  label: 'GPT-5.4',
                  section: 'cloud',
                  icon: 'provider:openai',
                  abilities: ['tools'],
                  available: true,
                  note: null,
                  progress: null,
                ),
              ],
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      // Trigger video call -> receives 4 KB HTTP 500 ASP.NET stack trace + headers.
      await tester.tap(find.byKey(const ValueKey('thread-header-video-call')));
      await tester.pumpAndSettle();

      // Zero RenderFlex / layout overflow exceptions.
      expect(tester.takeException(), isNull);

      // Bounded banner is shown with plain-English copy (no raw exception or headers).
      final banner = find.byKey(const ValueKey('call-plan-error-banner'));
      expect(banner, findsOneWidget);
      expect(tester.getSize(banner).height, lessThanOrEqualTo(108));
      expect(
        find.text(
          "Couldn't start the video call. The server ran into an error.",
        ),
        findsOneWidget,
      );
      expect(
        find.textContaining('System.UnauthorizedAccessException'),
        findsNothing,
      );
      expect(find.textContaining('HEADERS'), findsNothing);
      // No duplicate raw SnackBar dump.
      expect(find.byType(SnackBar), findsNothing);

      // Clicking Details opens scrollable diagnostics dialog with the raw trace.
      await tester.tap(find.byKey(const ValueKey('friendly-error-details')));
      await tester.pumpAndSettle();
      expect(tester.takeException(), isNull);
      expect(
        find.byKey(const ValueKey('error-diagnostics-dialog')),
        findsOneWidget,
      );
      expect(
        find.textContaining('Cross-brain security violation'),
        findsOneWidget,
      );
      expect(
        find.byKey(const ValueKey('error-diagnostics-copy')),
        findsOneWidget,
      );

      // Close diagnostics modal.
      await tester.tap(find.byKey(const ValueKey('error-diagnostics-close')));
      await tester.pumpAndSettle();
      expect(
        find.byKey(const ValueKey('error-diagnostics-dialog')),
        findsNothing,
      );

      // Dismiss banner cleanly.
      await tester.tap(find.byKey(const ValueKey('friendly-error-dismiss')));
      await tester.pumpAndSettle();
      expect(
        find.byKey(const ValueKey('call-plan-error-banner')),
        findsNothing,
      );
    },
  );

  testWidgets(
    'direct_webrtc launch plan falls back cleanly without raw Unsupported call launch plan error',
    (tester) async {
      tester.view.physicalSize = const Size(640, 420);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);

      final client = MockClient((request) async {
        return http.Response(
          jsonEncode({'kind': 'direct_webrtc', 'includeIno': true}),
          200,
        );
      });
      final api = CallApi(
        baseUri: Uri.parse('http://localhost:5310'),
        client: client,
      );

      await tester.pumpWidget(
        MaterialApp(
          theme: UiTheme.intochat(Brightness.dark),
          home: Scaffold(
            body: ConversationView(
              node: _buildConversationNode(),
              ctx: _buildNodeContext(),
              title: 'Ino',
              avatarKind: 'agent',
              conversationKey: 'conversations/main',
              callApi: api,
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      await tester.tap(find.byKey(const ValueKey('thread-header-call')));
      await tester.pumpAndSettle();

      expect(tester.takeException(), isNull);
      expect(find.textContaining('Unsupported call launch plan'), findsNothing);
      expect(
        find.byKey(const ValueKey('call-plan-error-banner')),
        findsOneWidget,
      );
    },
  );

  testWidgets(
    'VideoCallView sanitizes and bounds a 4 KB join error at 640x420 with zero overflow',
    (tester) async {
      tester.view.physicalSize = const Size(640, 420);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);

      final raw500 = _build4KbServer500StackTrace();
      final api = CallApi(
        baseUri: Uri.parse('http://localhost:5310'),
        client: MockClient((_) async => http.Response(raw500, 500)),
      );
      final controller = LiveKitCallController(
        api: api,
        conversationId: 'main',
        initialVideoEnabled: true,
      );
      addTearDown(controller.dispose);

      await tester.pumpWidget(
        MaterialApp(
          theme: UiTheme.intochat(Brightness.dark),
          home: VideoCallView(
            api: api,
            conversationId: 'main',
            callTitle: 'Ino',
            roomId: 'call-main',
            includeIno: true,
            initialVideoEnabled: true,
            controller: controller,
            onClose: () {},
          ),
        ),
      );

      await controller.connect(roomId: 'call-main', includeIno: true);
      await tester.pumpAndSettle();

      expect(tester.takeException(), isNull);
      final banner = find.byKey(const ValueKey('video-call-error-banner'));
      expect(banner, findsOneWidget);
      expect(tester.getSize(banner).height, lessThanOrEqualTo(108));
      expect(
        find.textContaining('System.UnauthorizedAccessException'),
        findsNothing,
      );
      expect(find.textContaining('HEADERS'), findsNothing);
    },
  );

  testWidgets(
    'showLiveKitCallOverlay positions MinimizedCallPill at bottom: 48 clearing the 32px OS bar',
    (tester) async {
      tester.view.physicalSize = const Size(900, 640);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);

      final api = CallApi(
        baseUri: Uri.parse('http://localhost:5310'),
        client: MockClient(
          (_) async => http.Response('{"detail":"offline"}', 503),
        ),
      );

      late BuildContext hostContext;
      await tester.pumpWidget(
        MaterialApp(
          theme: UiTheme.intochat(Brightness.dark),
          home: Builder(
            builder: (ctx) {
              hostContext = ctx;
              return const Scaffold(body: SizedBox.expand());
            },
          ),
        ),
      );

      showLiveKitCallOverlay(
        context: hostContext,
        api: api,
        conversationId: 'main',
        callTitle: 'Ino',
        roomId: 'call-main',
        includeIno: true,
        initialVideoEnabled: false,
      );
      await tester.pumpAndSettle();

      await tester.tap(find.text('Minimize'));
      await tester.pumpAndSettle();

      final pill = find.byType(MinimizedCallPill);
      expect(pill, findsOneWidget);
      final rect = tester.getRect(pill);
      // 640 viewport height - bottom edge must be >= 48px (clears 32px OS bottom bar).
      expect(640 - rect.bottom, closeTo(48, 0.5));

      // Clean up overlay entry before test ends.
      await tester.tap(find.byTooltip('End call'));
      await tester.pumpAndSettle();
    },
  );
}
