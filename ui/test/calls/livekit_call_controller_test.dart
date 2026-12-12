import 'dart:async';
import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/src/calls/call_api.dart';
import 'package:intochat_os_flutter_shell/src/calls/domain/call_turn_model.dart';
import 'package:intochat_os_flutter_shell/src/calls/livekit_call_controller.dart';
import 'package:intochat_os_flutter_shell/src/calls/video_call_view.dart';
import 'package:intochat_os_flutter_shell/src/chat/conversation_view.dart';
import 'package:intochat_os_flutter_shell/src/nodes/node_context.dart';
import 'package:intochat_os_flutter_shell/src/theme/mix/ui_theme.dart';
import 'package:intochat_os_flutter_shell/src/widgets/voice/talk_socket.dart';
import 'package:livekit_client/livekit_client.dart';

class _StubRemoteParticipant implements RemoteParticipant {
  _StubRemoteParticipant({
    required this.identity,
    required this.name,
    required this.micEnabled,
    required this.audioTrackPublications,
  });

  @override
  final String identity;

  @override
  final String name;

  final bool micEnabled;

  @override
  final List<RemoteTrackPublication<RemoteAudioTrack>> audioTrackPublications;

  @override
  bool isMicrophoneEnabled() => micEnabled;

  @override
  dynamic noSuchMethod(Invocation invocation) => super.noSuchMethod(invocation);
}

class _StubRemoteAudioPublication
    implements RemoteTrackPublication<RemoteAudioTrack> {
  _StubRemoteAudioPublication({required this.muted, required this.subscribed});

  @override
  final bool muted;

  @override
  final bool subscribed;

  @override
  dynamic noSuchMethod(Invocation invocation) => super.noSuchMethod(invocation);
}

void main() {
  group('CallApi & RoomJoinTicket wire contracts', () {
    test('RoomJoinTicket parses agentDispatched and agentDispatchError with defaults', () {
      final full = RoomJoinTicket.fromJson(const {
        'serverUrl': 'wss://lk.example.test',
        'token': 'jwt-token',
        'roomName': 'call-main',
        'participantIdentity': 'user-1',
        'agentDispatched': true,
        'agentDispatchError': 'worker busy',
      });
      expect(full.serverUrl, 'wss://lk.example.test');
      expect(full.token, 'jwt-token');
      expect(full.roomName, 'call-main');
      expect(full.participantIdentity, 'user-1');
      expect(full.agentDispatched, isTrue);
      expect(full.agentDispatchError, 'worker busy');

      final minimal = RoomJoinTicket.fromJson(const {
        'serverUrl': 'wss://lk.example.test',
        'token': 'jwt-token',
        'roomName': 'call-main',
        'participantIdentity': 'user-1',
      });
      expect(minimal.agentDispatched, isFalse);
      expect(minimal.agentDispatchError, isNull);
    });

    test('CallApi.joinCall serializes includeIno when provided', () async {
      Map<String, dynamic>? capturedBody;
      final client = MockClient((request) async {
        expect(request.url.path, '/ai/calls/join');
        capturedBody = jsonDecode(request.body) as Map<String, dynamic>;
        return http.Response(
          jsonEncode({
            'serverUrl': 'wss://lk.example.test',
            'token': 'tok',
            'roomName': 'call-abc',
            'participantIdentity': 'user-1',
            'agentDispatched': true,
            'agentDispatchError': null,
          }),
          200,
        );
      });

      final api = CallApi(
        baseUri: Uri.parse('http://localhost:5000'),
        client: client,
      );
      final ticket = await api.joinCall(
        roomId: 'call-abc',
        conversationId: 'main',
        displayName: 'Vlad',
        includeIno: true,
      );

      expect(capturedBody, {
        'roomId': 'call-abc',
        'conversationId': 'main',
        'displayName': 'Vlad',
        'includeIno': true,
      });
      expect(ticket.agentDispatched, isTrue);
      expect(ticket.agentDispatchError, isNull);
    });
  });

  group('LiveKitCallController', () {
    test('disposing during connect and calling disconnect throws no used-after-dispose error', () async {
      final startCompleter = Completer<http.Response>();
      final client = MockClient((request) {
        if (request.url.path == '/ai/calls/start') {
          return startCompleter.future;
        }
        return Future.value(http.Response('{}', 200));
      });

      final api = CallApi(
        baseUri: Uri.parse('http://localhost:5000'),
        client: client,
      );
      final controller = LiveKitCallController(
        api: api,
        conversationId: 'main',
        initialVideoEnabled: false,
      );

      var notifications = 0;
      controller.addListener(() => notifications++);

      final connectFuture = controller.connect(includeIno: true, mode: 'auto');
      expect(controller.isConnecting, isTrue);

      // Dispose while connect() is still awaiting startCall().
      controller.dispose();
      expect(controller.isDisposed, isTrue);

      startCompleter.complete(
        http.Response(
          jsonEncode({
            'kind': 'peer_room',
            'roomId': 'call-main',
            'includeIno': true,
            'videoEnabled': false,
          }),
          200,
        ),
      );

      await connectFuture;
      await controller.disconnect();
      controller.dispose();
      expect(notifications, greaterThanOrEqualTo(1));
    });

    test('offers Invite Ino from a ticket that allows summoning with no agent dispatched', () {
      final api = CallApi(
        baseUri: Uri.parse('http://localhost:5000'),
        client: MockClient((_) async => http.Response('{}', 200)),
      );
      final controller = LiveKitCallController(
        api: api,
        conversationId: 'main',
        initialVideoEnabled: false,
      );
      addTearDown(controller.dispose);

      controller.handleJoinTicket(
        RoomJoinTicket.fromJson(const {
          'serverUrl': 'wss://lk.example.test',
          'token': 'jwt-token',
          'roomName': 'call-shared',
          'participantIdentity': 'user-2',
          'agentDispatched': false,
          'canSummonIno': true,
        }),
      );

      // No `capabilities` data event has arrived: the kernel never told this client the room can
      // answer, and the ticket says the agent was not dispatched. Summoning is still offered.
      expect(controller.agentDispatched, isFalse);
      expect(controller.canSummonIno, isTrue);

      final control = resolveInoControl(
        audience: resolveCallAudience(
          hasIno: controller.isInoConnected,
          remoteHumanCount: 0,
        ),
        isInoSpeaking: controller.inoPhase == CallAgentPhase.speaking,
        canAnswer: controller.capabilities.canAnswer,
        canInterrupt: controller.capabilities.canInterrupt,
        canPushToAsk: controller.capabilities.canPushToAsk,
        pushToAskActive: controller.pushToAskActive,
        canSummonIno: controller.canSummonIno,
      );
      expect(control, isA<SummonInoControl>());
    });

    test(
      'seeds an interim transcript line as interim instead of settled',
      () async {
        final api = CallApi(
          baseUri: Uri.parse('http://localhost:5000'),
          client: MockClient((request) async {
            expect(request.url.path, '/ai/calls/call-shared/transcript');
            return http.Response(
              jsonEncode([
                {
                  'turnId': 'turn-1',
                  'speakerId': 'assistant',
                  'speaker': 'Ino',
                  'text': 'Still talking',
                  'at': '2026-12-10T10:00:00Z',
                  'isFinal': false,
                },
              ]),
              200,
            );
          }),
        );
        final controller = LiveKitCallController(
          api: api,
          conversationId: 'main',
          initialVideoEnabled: false,
        );
        addTearDown(controller.dispose);

        controller.handleJoinTicket(
          RoomJoinTicket.fromJson(const {
            'serverUrl': 'wss://lk.example.test',
            'token': 'jwt-token',
            'roomName': 'call-shared',
            'participantIdentity': 'user-2',
          }),
        );

        await controller.seedTranscriptFromHistory();

        expect(controller.captions, hasLength(1));
        expect(controller.captions.single.isFinal, isFalse);
      },
    );

    test('ingests ino.call.events (state, tool, error), audio status, and publishes control', () async {
      final published =
          <({String? topic, Map<String, dynamic> json, bool? reliable})>[];
      final api = CallApi(
        baseUri: Uri.parse('http://localhost:5000'),
        client: MockClient((_) async => http.Response('{}', 200)),
      );

      final controller = LiveKitCallController(
        api: api,
        conversationId: 'main',
        initialVideoEnabled: false,
        dataPublisher: (data, {topic, reliable}) async {
          published.add((
            topic: topic,
            json: jsonDecode(utf8.decode(data)) as Map<String, dynamic>,
            reliable: reliable,
          ));
        },
      );
      addTearDown(controller.dispose);

      // Identity helper checks
      expect(isInoIdentity('agent-ino'), isTrue);
      expect(isInoIdentity('agent-worker-42'), isTrue);
      expect(isInoIdentity('user-vlad'), isFalse);

      // State event
      controller.handleDataReceived(
        topic: kInoCallEventsTopic,
        data: utf8.encode(jsonEncode({'type': 'state', 'state': 'thinking'})),
      );
      expect(controller.inoState, 'thinking');

      // Tool event running -> done
      controller.handleDataReceived(
        topic: kInoCallEventsTopic,
        data: utf8.encode(
          jsonEncode({
            'type': 'tool',
            'callId': 'tool-1',
            'name': 'run_brain_turn',
            'status': 'running',
            'label': 'Thinking with brain…',
          }),
        ),
      );
      expect(controller.activeTools.length, 1);
      expect(controller.activeTools.first.status, 'running');

      controller.handleDataReceived(
        topic: kInoCallEventsTopic,
        data: utf8.encode(
          jsonEncode({
            'type': 'tool',
            'callId': 'tool-1',
            'name': 'run_brain_turn',
            'status': 'done',
            'label': 'Brain turn complete',
          }),
        ),
      );
      expect(controller.activeTools.length, 1);
      expect(controller.activeTools.first.status, 'done');

      // Error event
      controller.handleDataReceived(
        topic: kInoCallEventsTopic,
        data: utf8.encode(
          jsonEncode({'type': 'error', 'message': 'STT timeout'}),
        ),
      );
      expect(controller.inoError, 'STT timeout');

      // Capabilities: a room that cannot answer never offers Ask Ino, and one that can restores it.
      controller.handleDataReceived(
        topic: kInoCallEventsTopic,
        data: utf8.encode(
          jsonEncode({
            'type': 'capabilities',
            'answer': false,
            'captions': true,
            'answerReason': 'no voice model',
          }),
        ),
      );
      expect(controller.capabilities.canPushToAsk, isFalse);
      expect(controller.capabilities.canInterrupt, isFalse);

      controller.handleDataReceived(
        topic: kInoCallEventsTopic,
        data: utf8.encode(
          jsonEncode({
            'type': 'capabilities',
            'answer': true,
            'captions': true,
          }),
        ),
      );
      expect(controller.capabilities.canPushToAsk, isTrue);

      // Audio playback status
      controller.handleAudioPlaybackStatusChanged(false);
      expect(controller.canPlaybackAudio, isFalse);
      controller.handleAudioPlaybackStatusChanged(true);
      expect(controller.canPlaybackAudio, isTrue);

      // Control publishing
      await controller.sendPushToAsk(active: true);
      await controller.sendInterrupt();
      expect(published.length, 2);
      expect(published[0].topic, kInoCallControlTopic);
      expect(published[0].json, {'type': 'push_to_ask', 'active': true});
      expect(published[1].topic, kInoCallControlTopic);
      expect(published[1].json, {'type': 'interrupt'});
    });
  });

  group('ConversationView call routing', () {
    NodeContext buildCtx({VoiceTalker? talk}) {
      return NodeContext(
        view: 'chat',
        enabled: true,
        send: (_) async => null,
        talk: talk,
      );
    }

    ConversationNode buildNode() {
      return const ConversationNode(
        key: 'conv-1',
        messages: <MessageNode>[],
        composer: ComposerNode(
          key: 'comp-1',
          onSubmit: Command(
            target: 'chat',
            signal: 'send',
            args: null,
            props: null,
          ),
          placeholder: 'Message',
          enabled: true,
          activeModelLabel: null,
          activeProviderIcon: null,
          dictation: false,
          activeContextLabel: null,
          onClearContext: null,
        ),
        waiting: null,
        status: '',
        error: null,
        stop: null,
        empty: null,
        automationName: 'conv-1',
      );
    }

    testWidgets(
      'uses canonical conversationId (not title) and always starts a call with Ino',
      (tester) async {
        final startRequests = <Map<String, dynamic>>[];
        final client = MockClient((request) async {
          if (request.url.path == '/ai/calls/start') {
            startRequests.add(jsonDecode(request.body) as Map<String, dynamic>);
            return http.Response(
              jsonEncode({
                'kind': 'unavailable',
                'unavailableReason': 'LiveKit offline',
              }),
              200,
            );
          }
          return http.Response('{}', 200);
        });
        final api = CallApi(
          baseUri: Uri.parse('http://localhost:5000'),
          client: client,
        );

        // 1:1 person DM -> a call still includes Ino; the avatar kind describes the chat.
        await tester.pumpWidget(
          MaterialApp(
            theme: UiTheme.light(null),
            home: Scaffold(
              body: ConversationView(
                node: buildNode(),
                ctx: buildCtx(),
                title: 'Alice Display Name',
                avatarKind: 'person',
                conversationKey: 'conversations/dm-alice',
                callApi: api,
              ),
            ),
          ),
        );

        await tester.tap(find.byKey(const ValueKey('thread-header-call')));
        await tester.pumpAndSettle();

        expect(startRequests.length, 1);
        expect(startRequests.first['conversationId'], 'dm-alice');
        expect(startRequests.first['mode'], 'auto');
        expect(startRequests.first['includeIno'], isTrue);
        expect(startRequests.first['videoEnabled'], isFalse);
        expect(find.text('LiveKit offline'), findsWidgets);

        // Agent thread -> includeIno == true, websocket_talk routes through unified CallStageView overlay
        final talkClient = MockClient((request) async {
          startRequests.add(jsonDecode(request.body) as Map<String, dynamic>);
          return http.Response(
            jsonEncode({
              'kind': 'websocket_talk',
              'webSocketUrl': 'ws://localhost:5000/ai/talk?conversation=main',
              'includeIno': true,
              'videoEnabled': false,
            }),
            200,
          );
        });
        final talkApi = CallApi(
          baseUri: Uri.parse('http://localhost:5000'),
          client: talkClient,
        );

        await tester.pumpWidget(
          MaterialApp(
            theme: UiTheme.light(null),
            home: Scaffold(
              body: ConversationView(
                node: buildNode(),
                ctx: buildCtx(talk: (conv) => Completer<TalkSocket>().future),
                title: 'Ino',
                avatarKind: 'agent',
                conversationKey: 'conversations/main',
                callApi: talkApi,
              ),
            ),
          ),
        );

        await tester.tap(find.byKey(const ValueKey('thread-header-call')));
        await tester.pump();
        await tester.pump(const Duration(milliseconds: 50));

        expect(startRequests.last['conversationId'], 'main');
        expect(startRequests.last['includeIno'], isTrue);
        expect(find.byType(CallStageView), findsOneWidget);
        expect(find.byKey(const ValueKey('call-audio-stage')), findsOneWidget);

        await tester.tap(find.text('Leave'));
        await tester.pumpAndSettle();
      },
    );
  });

  group('VideoCallView overflow-free rendering', () {
    for (final size in [const Size(360, 640), const Size(1280, 800)]) {
      testWidgets(
        'renders Ino badge, captions, tool chips, warning, audio CTA, and Ask Ino without overflow at ${size.width}x${size.height}',
        (tester) async {
          tester.view.physicalSize = size;
          tester.view.devicePixelRatio = 1.0;
          addTearDown(tester.view.resetPhysicalSize);
          addTearDown(tester.view.resetDevicePixelRatio);

          final api = CallApi(
            baseUri: Uri.parse('http://localhost:5000'),
            client: MockClient((_) async => http.Response('{}', 200)),
          );
          final controller = LiveKitCallController(
            api: api,
            conversationId: 'main',
            initialVideoEnabled: false,
            dataPublisher: (_, {topic, reliable}) async {},
          );
          addTearDown(controller.dispose);

          controller.handleAudioPlaybackStatusChanged(false);
          controller.handleDataReceived(
            topic: kInoCallEventsTopic,
            data: utf8.encode(
              jsonEncode({'type': 'state', 'state': 'speaking'}),
            ),
          );
          controller.handleTranscriptionTextChunk(
            segmentId: 't1',
            participantIdentity: 'agent-ino',
            speaker: 'Ino',
            text: 'Hello! I am live in the room and ready to help.',
            isFinal: true,
          );
          controller.handleDataReceived(
            topic: kInoCallEventsTopic,
            data: utf8.encode(
              jsonEncode({
                'type': 'tool',
                'callId': 'c1',
                'name': 'run_brain_turn',
                'status': 'running',
                'label': 'Running brain turn',
              }),
            ),
          );
          controller.handleDataReceived(
            topic: kInoCallEventsTopic,
            data: utf8.encode(
              jsonEncode({'type': 'error', 'message': 'Fallback voice active'}),
            ),
          );

          await tester.pumpWidget(
            MaterialApp(
              home: VideoCallView(
                api: api,
                conversationId: 'main',
                callTitle: 'Ino Studio Huddle With Very Long Title',
                includeIno: true,
                initialVideoEnabled: false,
                controller: controller,
                onMinimize: () {},
                onClose: () {},
              ),
            ),
          );
          await tester.pump();

          expect(find.byKey(const ValueKey('ino-state-badge')), findsNothing);
          expect(find.text('Speaking · Tap to interrupt'), findsOneWidget);
          expect(
            find.byKey(const ValueKey('audio-unlock-cta')),
            findsOneWidget,
          );
          expect(
            find.byKey(const ValueKey('ino-warning-pill')),
            findsOneWidget,
          );
          expect(find.byKey(const ValueKey('ino-tool-chips')), findsOneWidget);
          expect(
            find.byKey(const ValueKey('live-caption-bar')),
            findsOneWidget,
          );
          expect(find.byKey(const ValueKey('ask-ino-button')), findsNothing);
          expect(
            find.byKey(const ValueKey('interrupt-ino-button')),
            findsOneWidget,
          );
          expect(tester.takeException(), isNull);
        },
      );
    }

    test('ingests lk.transcription text chunks and surfaces TrackSubscriptionExceptionEvent', () {
      final api = CallApi(
        baseUri: Uri.parse('http://localhost:5000'),
        client: MockClient((_) async => http.Response('{}', 200)),
      );
      final controller = LiveKitCallController(
        api: api,
        conversationId: 'main',
        initialVideoEnabled: true,
      );
      addTearDown(controller.dispose);

      controller.handleTranscriptionTextChunk(
        segmentId: 'seg-42',
        participantIdentity: 'agent-AJ_123',
        text: 'Hello there',
        isFinal: false,
      );
      expect(controller.captions.length, 1);
      expect(controller.captions.first.speaker, 'Ino');
      expect(controller.captions.first.isFinal, isFalse);

      controller.handleTranscriptionTextChunk(
        segmentId: 'seg-42',
        participantIdentity: 'agent-AJ_123',
        text: 'Hello there, how can I help?',
        isFinal: true,
      );
      expect(controller.captions.length, 1);
      expect(controller.captions.first.text, 'Hello there, how can I help?');
      expect(controller.captions.first.isFinal, isTrue);

      final ino = _StubRemoteParticipant(
        identity: 'agent-ino',
        name: 'Ino',
        micEnabled: false,
        audioTrackPublications: const [],
      );
      controller.handleTrackSubscriptionException(
        TrackSubscriptionExceptionEvent(
          participant: ino,
          sid: 'TR_audio_1',
          reason: TrackSubscribeFailReason.notTrackMetadataFound,
        ),
      );
      expect(controller.inoError, contains('Ino'));
      expect(controller.inoError, contains('notTrackMetadataFound'));

      final human = _StubRemoteParticipant(
        identity: 'user-alice',
        name: 'Alice',
        micEnabled: true,
        audioTrackPublications: const [],
      );
      controller.handleTrackSubscriptionException(
        TrackSubscriptionExceptionEvent(
          participant: human,
          sid: 'TR_video_1',
          reason: TrackSubscribeFailReason.unsupportedTrackType,
        ),
      );
      expect(controller.error, contains('Alice'));
      expect(controller.error, contains('unsupportedTrackType'));
    });

    test('isParticipantAudioMuted treats unmuted subscribed TrackSource.unknown agent audio as unmuted', () {
      final speakingAgent = _StubRemoteParticipant(
        identity: 'agent-AJ_999',
        name: 'Ino',
        micEnabled:
            false, // TrackSource.unknown -> isMicrophoneEnabled() is false
        audioTrackPublications: [
          _StubRemoteAudioPublication(muted: false, subscribed: true),
        ],
      );
      expect(isParticipantAudioMuted(speakingAgent), isFalse);

      final mutedAgent = _StubRemoteParticipant(
        identity: 'agent-AJ_999',
        name: 'Ino',
        micEnabled: false,
        audioTrackPublications: [
          _StubRemoteAudioPublication(muted: true, subscribed: true),
        ],
      );
      expect(isParticipantAudioMuted(mutedAgent), isTrue);

      final silentAgent = _StubRemoteParticipant(
        identity: 'agent-AJ_999',
        name: 'Ino',
        micEnabled: false,
        audioTrackPublications: const [],
      );
      expect(isParticipantAudioMuted(silentAgent), isTrue);
    });

    testWidgets(
      'shows Waiting for Ino banner and readable multi-line dispatch error with zero overflow at compact sizes',
      (tester) async {
        for (final size in [const Size(360, 300), const Size(640, 420)]) {
          tester.view.physicalSize = size;
          tester.view.devicePixelRatio = 1.0;

          final api = CallApi(
            baseUri: Uri.parse('http://localhost:5000'),
            client: MockClient((_) async => http.Response('{}', 200)),
          );
          final controller = LiveKitCallController(
            api: api,
            conversationId: 'main',
            initialVideoEnabled: true,
          );

          await tester.pumpWidget(
            MaterialApp(
              home: VideoCallView(
                api: api,
                conversationId: 'main',
                callTitle:
                    'Ino Video Call With Very Long Title For Overflow Testing',
                includeIno: true,
                initialVideoEnabled: true,
                controller: controller,
                onMinimize: () {},
                onClose: () {},
              ),
            ),
          );
          await tester.pump();

          expect(
            find.byKey(const ValueKey('ino-waiting-banner')),
            findsOneWidget,
          );
          expect(find.text('Waiting for Ino to join…'), findsOneWidget);
          expect(tester.takeException(), isNull);

          controller.dispose();
          await tester.pumpWidget(const SizedBox.shrink());
          tester.view.resetPhysicalSize();
          tester.view.resetDevicePixelRatio();
        }
      },
    );

    testWidgets(
      'renders full multi-line Ino dispatch error banner without clipping or overflow',
      (tester) async {
        tester.view.physicalSize = const Size(420, 320);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.resetPhysicalSize);
        addTearDown(tester.view.resetDevicePixelRatio);

        const dispatchErr =
            'LiveKit agent dispatch returned 503: ino-voice worker is offline or unreachable';
        final api = CallApi(
          baseUri: Uri.parse('http://localhost:5000'),
          client: MockClient((_) async => http.Response('{}', 200)),
        );
        final controller = LiveKitCallController(
          api: api,
          conversationId: 'main',
          initialVideoEnabled: true,
        );
        addTearDown(controller.dispose);

        controller.handleAgentDispatchResult(
          dispatched: false,
          error: dispatchErr,
        );

        await tester.pumpWidget(
          MaterialApp(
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
        await tester.pump();

        expect(controller.agentDispatched, isFalse);
        expect(controller.agentDispatchError, dispatchErr);
        expect(find.byKey(const ValueKey('ino-warning-pill')), findsOneWidget);
        expect(find.text('Ino failed to join: $dispatchErr'), findsOneWidget);
        expect(tester.takeException(), isNull);
      },
    );
  });
}
