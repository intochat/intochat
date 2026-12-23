import 'dart:async';

import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/chat_workspace_client.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/chat_workspace_controller.dart';
import 'package:intochat_os_flutter_shell/workspace/shell_activation_router.dart';

void main() {
  group('BrainChatWorkspaceClient (exact C# IntoChat.Chat signal parity)', () {
    test('parses exact C# partitioned ReadChatShelf, ReadChatThread, CallSummaryDto, signal payloads, and conversations/\$threadId signals', () async {
      final asked = <(String, Map<String, Object?>, String)>[];
      final watched = <(String, String, String)>[];
      final signalCtrl = StreamController<Map<String, dynamic>>.broadcast();
      addTearDown(signalCtrl.close);

      final session = BrainSessionController(
        brainId: 'brain-owner',
        askSignal: (requestSignal, payload, expectedReply) async {
          asked.add((
            requestSignal,
            Map<String, Object?>.of(payload),
            expectedReply,
          ));
          switch (requestSignal) {
            case 'chat.shelf.read':
              return {
                'shelf': {
                  'activeThreadId': 'main',
                  'favourites': [
                    {
                      'id': 'main',
                      'title': 'Ino',
                      'kind': 'DirectAssistant',
                      'trustPosture': 'OwnerTrusted',
                      'updatedAt': '2026-12-05T02:00:00Z',
                      'preview': 'Ready when you are.',
                      'unreadCount': 0,
                      'isPinned': true,
                      'isFavourite': true,
                      'archived': false,
                      'isHost': true,
                      'modelChoice': 'anthropic/claude-sonnet-4',
                      'hostBrainId': 'brain-owner',
                      'canCall': true,
                      'isMain': true,
                    },
                  ],
                  'pinned': [
                    {
                      'id': 'main',
                      'title': 'Ino',
                      'kind': 'DirectAssistant',
                      'trustPosture': 'OwnerTrusted',
                      'updatedAt': '2026-12-05T02:00:00Z',
                      'preview': 'Ready when you are.',
                      'unreadCount': 0,
                      'isPinned': true,
                      'isFavourite': true,
                      'archived': false,
                      'isHost': true,
                      'modelChoice': 'anthropic/claude-sonnet-4',
                      'hostBrainId': 'brain-owner',
                      'canCall': true,
                      'isMain': true,
                    },
                    {
                      'id': 'squad-arch',
                      'title': 'Architecture Squad',
                      'kind': 'Squad',
                      'trustPosture': 'OwnerTrusted',
                      'isPinned': true,
                      'isFavourite': false,
                      'archived': false,
                      'canCall': true,
                      'isMain': false,
                    },
                  ],
                  'folders': ['Engineering', 'Design'],
                  'today': [
                    {
                      'id': 'ino-today-1',
                      'title': 'Sprint notes',
                      'kind': 'DirectAssistant',
                      'trustPosture': 'OwnerTrusted',
                      'preview': 'Drafted checklist',
                      'isPinned': false,
                      'isFavourite': false,
                      'archived': false,
                      'canCall': true,
                      'isMain': false,
                    },
                  ],
                  'friendsAndRooms': [
                    {
                      'id': 'dm-sam',
                      'title': 'Sam Rivera',
                      'kind': 'DirectPerson',
                      'trustPosture': 'CrossBrainShared',
                      'unreadCount': 2,
                      'isPinned': false,
                      'isFavourite': false,
                      'archived': false,
                      'isHost': false,
                      'hostBrainId': 'brain-sam',
                      'canCall': true,
                      'activeCallRoomId': 'livekit-room-42',
                      'isMain': false,
                    },
                    {
                      'id': 'room-design',
                      'title': 'Design Review',
                      'kind': 'SharedRoom',
                      'trustPosture': 'CrossBrainShared',
                      'canCall': true,
                      'isMain': false,
                    },
                  ],
                  'archived': [
                    {
                      'id': 'ino-archived-1',
                      'title': 'Old triage',
                      'kind': 'DirectAssistant',
                      'archived': true,
                      'isMain': false,
                    },
                  ],
                  'totalUnread': 2,
                  'pendingFriendRequestCount': 3,
                  'models': {
                    'defaultModelId': 'anthropic/claude-sonnet-4',
                    'options': [
                      {
                        'id': 'anthropic/claude-sonnet-4',
                        'displayName': 'Claude Sonnet 4',
                        'provider': 'Anthropic',
                        'ready': true,
                        'isLocal': false,
                        'isDefault': true,
                        'supportsVision': true,
                        'supportsTools': true,
                        'supportsReasoning': true,
                      },
                      {
                        'id': 'ollama/gemma4:12b',
                        'displayName': 'Gemma 4 12B',
                        'provider': 'Ollama',
                        'ready': false,
                        'isLocal': true,
                        'isDefault': false,
                        'supportsVision': false,
                        'supportsTools': true,
                        'supportsReasoning': false,
                      },
                    ],
                  },
                },
              };
            case 'chat.thread.read':
              return {
                'page': {
                  'thread': {
                    'id': 'dm-sam',
                    'title': 'Sam Rivera',
                    'kind': 'DirectPerson',
                    'trustPosture': 'CrossBrainShared',
                    'unreadCount': 2,
                    'canCall': true,
                    'activeCallRoomId': 'livekit-room-42',
                    'hostBrainId': 'brain-sam',
                    'isMain': false,
                  },
                  'revision': 19,
                  'hasActiveRun': true,
                  'activeRunId': 'run-77',
                  'blocked': false,
                  'blockedReason': null,
                  'activeModelId': 'anthropic/claude-sonnet-4',
                  'seatedAgents': [
                    {
                      'agentId': 'ino',
                      'displayName': 'Ino',
                      'handle': '@ino',
                      'memoryScopeKey': 'room:dm-sam',
                      'isLead': true,
                      'model': 'anthropic/claude-sonnet-4',
                    },
                  ],
                  'presence': [
                    {
                      'account': 'acct-sam',
                      'displayName': 'Sam Rivera',
                      'isOnline': true,
                      'isTyping': false,
                      'isAgent': false,
                      'lastSeenAt': '2026-12-05T02:01:00Z',
                    },
                  ],
                  'messages': [
                    {
                      'entryId': 'e-1',
                      'role': 'user',
                      'isSelf': true,
                      'authorId': 'acct-me',
                      'authorName': 'Vhorb',
                      'text': 'Hello Sam',
                      'at': '2026-12-05T02:00:10Z',
                      'reactions': [
                        {
                          'emoji': 'thumbs_up',
                          'accounts': ['acct-sam', 'acct-me'],
                        },
                      ],
                    },
                    {
                      'entryId': 'e-2',
                      'role': 'assistant',
                      'authorId': 'ino',
                      'authorName': 'Ino',
                      'text': 'Summary posted.',
                      'at': '2026-12-05T02:00:20Z',
                      'modelId': 'anthropic/claude-sonnet-4',
                      'toolNames': ['ai_memory_search', 'web_read'],
                      'deleted': false,
                    },
                    {
                      'entryId': 'e-3',
                      'role': 'call_summary',
                      'authorId': 'system',
                      'authorName': 'System',
                      'text': '',
                      'at': '2026-12-05T02:01:30Z',
                      'callSummary': {
                        'roomId': 'livekit-room-42',
                        'mode': 'video',
                        'durationSeconds': 95,
                        'participants': ['Vhorb', 'Sam Rivera', 'Ino'],
                        'toolsUsed': ['search_notes'],
                        'transcript': [
                          {
                            'speaker': 'Vhorb',
                            'text': 'Can you see my screen?',
                            'at': '2026-12-05T02:00:40Z',
                          },
                          {
                            'speaker': 'Sam Rivera',
                            'text': 'Yes, looks crisp.',
                            'at': '2026-12-05T02:00:50Z',
                          },
                        ],
                        'startedAt': '2026-12-05T02:00:00Z',
                        'endedAt': '2026-12-05T02:01:35Z',
                      },
                    },
                  ],
                },
              };
            case 'chat.message.send':
              return {'threadId': 'dm-sam', 'runId': 'run-78', 'revision': 20};
            case 'chat.thread.create-session':
              return {
                'thread': {
                  'id': 'ino-new',
                  'kind': 'DirectAssistant',
                  'title': 'New chat',
                },
              };
            case 'chat.thread.create-dm':
              return {
                'thread': {
                  'id': 'dm-sam',
                  'kind': 'DirectPerson',
                  'title': 'Sam Rivera',
                },
              };
            case 'chat.thread.create-room':
              return {
                'thread': {
                  'id': 'room-design',
                  'kind': 'SharedRoom',
                  'title': 'Design sprint',
                },
              };
            case 'chat.thread.manage':
              if (payload['action'] == 'ClearToday') {
                return {'threadId': 'main', 'revision': 21, 'count': 3};
              }
              return {
                'threadId': payload['threadId'] ?? 'main',
                'revision': 21,
              };
            default:
              return const {};
          }
        },
        watchSignal: (contract, key, signal) {
          watched.add((contract, key, signal));
          return signalCtrl.stream;
        },
      );
      addTearDown(session.dispose);

      final client = BrainChatWorkspaceClient(session: session);

      final shelf = await client.getShelf(includeArchived: true);
      expect(shelf.mainInoThread?.threadId, 'main');
      expect(shelf.favourites.map((t) => t.threadId), ['main']);
      expect(shelf.pinnedInoThreads.map((t) => t.threadId), [
        'main',
        'squad-arch',
      ]);
      expect(shelf.todayInoSessions.map((t) => t.threadId), ['ino-today-1']);
      expect(shelf.friendsAndRooms.map((t) => t.threadId), [
        'dm-sam',
        'room-design',
      ]);
      expect(shelf.friendsAndRooms[0].kind, ChatThreadKind.dm);
      expect(shelf.friendsAndRooms[0].inCall, isTrue);
      expect(shelf.friendsAndRooms[0].activeCallRoomId, 'livekit-room-42');
      expect(shelf.friendsAndRooms[0].trustPosture, 'CrossBrainShared');
      expect(shelf.friendsAndRooms[1].kind, ChatThreadKind.room);
      expect(shelf.archivedThreads.map((t) => t.threadId), ['ino-archived-1']);
      expect(shelf.archivedCount, 1);
      expect(shelf.totalUnread, 2);
      expect(shelf.folders, ['Engineering', 'Design']);
      expect(shelf.defaultModel, 'anthropic/claude-sonnet-4');
      expect(shelf.defaultModelLabel, 'Claude Sonnet 4');
      expect(shelf.defaultModelAvailable, isTrue);
      expect(shelf.models, hasLength(2));
      expect(shelf.models[0].label, 'Claude Sonnet 4');
      expect(shelf.models[0].available, isTrue);
      expect(shelf.models[1].label, 'Gemma 4 12B');
      expect(shelf.models[1].available, isFalse);

      final page = await client.getThread('dm-sam', sinceRevision: 0);
      expect(page.revision, 19);
      expect(page.hasActiveRun, isTrue);
      expect(page.activeRunId, 'run-77');
      expect(page.runStatus, ChatRunStatus.running);
      expect(page.activeModel, 'anthropic/claude-sonnet-4');
      expect(page.presenceMembers.single.account, 'acct-sam');
      expect(page.presence?.onlineCount, 1);
      expect(page.entries, hasLength(3));
      expect(page.entries[0].isSelf, isTrue);
      expect(page.entries[0].reactions, hasLength(1));
      expect(page.entries[0].reactions.single.emoji, 'thumbs_up');
      expect(page.entries[0].reactions.single.accounts, hasLength(2));
      expect(page.entries[0].reactions.single.accounts, [
        'acct-sam',
        'acct-me',
      ]);
      expect(page.entries[1].isIno, isTrue);
      expect(page.entries[1].reactions, isEmpty);
      expect(page.entries[1].toolNames, ['ai_memory_search', 'web_read']);
      expect(page.entries[2].kind, ChatEntryKind.callSummary);
      expect(page.entries[2].callSummary?.roomId, 'livekit-room-42');
      expect(page.entries[2].callSummary?.isVideo, isTrue);
      expect(page.entries[2].callSummary?.participantCount, 3);
      expect(page.entries[2].callSummary?.toolsUsed, ['search_notes']);
      expect(page.entries[2].callSummary?.formattedDuration, '1m 35s');
      expect(
        page.entries[2].callSummary?.transcript.first.timestamp,
        '2026-12-05T02:00:40Z',
      );

      await client.sendMessage('dm-sam', 'Ship it', clientMessageId: 'cid-1');
      final sendCall = asked.singleWhere((c) => c.$1 == 'chat.message.send');
      expect(sendCall.$2, {
        'threadId': 'dm-sam',
        'text': 'Ship it',
        'clientMessageId': 'cid-1',
      });
      expect(sendCall.$3, 'chat.message.sent');

      await client.regenerateReply('dm-sam', 'e-2');
      final cleared = await client.clearTodaySessions();
      expect(cleared, 3);
      await client.markRead('dm-sam', 19);

      final regenerateCall = asked.singleWhere(
        (c) => c.$1 == 'chat.reply.regenerate',
      );
      expect(regenerateCall.$2, {'threadId': 'dm-sam', 'replyEntryId': 'e-2'});

      final markReadCall = asked.singleWhere(
        (c) => c.$1 == 'chat.thread.manage' && c.$2['action'] == 'MarkRead',
      );
      expect(markReadCall.$2['threadId'], 'dm-sam');
      expect(markReadCall.$2['revision'], 19);

      final subs = [
        client.watchShelfChanges().listen((_) {}),
        client.watchConversationChanged('dm-sam').listen((_) {}),
        client.watchTextDelta('dm-sam').listen((_) {}),
        client.watchTyping('dm-sam').listen((_) {}),
      ];
      for (final sub in subs) {
        await sub.cancel();
      }

      expect(watched, [
        ('chat.shelf', 'default', 'chat.shelf.changed'),
        ('conversation', 'conversations/dm-sam', 'conversation.changed'),
        ('conversation', 'conversations/dm-sam', 'conversation.text-delta'),
        ('conversation', 'conversations/dm-sam', 'conversation.typing'),
      ]);
    });

    test('ChatWorkspaceController tracks single-account typing events and text-delta streaming', () async {
      final deltaCtrl = StreamController<Map<String, dynamic>>.broadcast();
      final typingCtrl = StreamController<Map<String, dynamic>>.broadcast();
      final changedCtrl = StreamController<Map<String, dynamic>>.broadcast();
      addTearDown(() async {
        await deltaCtrl.close();
        await typingCtrl.close();
        await changedCtrl.close();
      });

      var hasActiveRun = true;
      final session = BrainSessionController(
        brainId: 'brain-1',
        askSignal: (requestSignal, payload, expectedReply) async {
          if (requestSignal == 'chat.shelf.read') {
            return {
              'shelf': {
                'activeThreadId': 'dm-sam',
                'friendsAndRooms': [
                  {
                    'id': 'dm-sam',
                    'title': 'Sam Rivera',
                    'kind': 'DirectPerson',
                    'canCall': true,
                  },
                ],
                'models': {
                  'defaultModelId': 'claude-sonnet-4',
                  'options': [
                    {
                      'id': 'claude-sonnet-4',
                      'displayName': 'Claude Sonnet 4',
                      'provider': 'Anthropic',
                      'ready': true,
                    },
                  ],
                },
              },
            };
          }
          if (requestSignal == 'chat.thread.read') {
            return {
              'page': {
                'thread': {
                  'id': 'dm-sam',
                  'title': 'Sam Rivera',
                  'kind': 'DirectPerson',
                  'canCall': true,
                },
                'revision': 4,
                'hasActiveRun': hasActiveRun,
                'activeModelId': 'claude-sonnet-4',
                'presence': [
                  {
                    'account': 'acct-sam',
                    'displayName': 'Sam Rivera',
                    'isOnline': true,
                    'isTyping': false,
                    'isAgent': false,
                  },
                ],
                'messages': const <Object?>[],
              },
            };
          }
          return const {};
        },
        watchSignal: (contract, key, signal) {
          if (signal == 'conversation.text-delta') return deltaCtrl.stream;
          if (signal == 'conversation.typing') return typingCtrl.stream;
          if (signal == 'conversation.changed') return changedCtrl.stream;
          return const Stream.empty();
        },
      );
      addTearDown(session.dispose);

      final ctrl = ChatWorkspaceController(
        client: BrainChatWorkspaceClient(session: session),
        enablePresenceHeartbeat: false,
      );
      addTearDown(ctrl.dispose);

      await ctrl.initialize();
      expect(ctrl.activeModelLabel, 'Claude Sonnet 4');

      typingCtrl.add({'id': 'dm-sam', 'account': 'acct-sam', 'isTyping': true});
      await Future<void>.delayed(Duration.zero);
      expect(ctrl.typingNames, ['Sam Rivera']);

      typingCtrl.add({
        'id': 'dm-sam',
        'account': 'acct-sam',
        'isTyping': false,
      });
      await Future<void>.delayed(Duration.zero);
      expect(ctrl.typingNames, isEmpty);

      deltaCtrl.add({
        'id': 'dm-sam',
        'entry': 'e-9',
        'delta': 'Hello ',
        'at': '2026-12-05T02:00:00Z',
      });
      deltaCtrl.add({
        'id': 'dm-sam',
        'entry': 'e-9',
        'delta': 'world',
        'at': '2026-12-05T02:00:01Z',
      });
      await Future<void>.delayed(Duration.zero);
      expect(ctrl.streamingBuffer, 'Hello world');

      hasActiveRun = false;
      changedCtrl.add({'id': 'dm-sam', 'revision': 5});
      await Future<void>.delayed(const Duration(milliseconds: 20));
      expect(ctrl.streamingBuffer, isEmpty);
    });

    test('ShellActivationRouter extracts threadId from os://window/open?app=ino&args={"threadId":"..."}', () async {
      final navigated = <(String mode, String? threadId, String? section)>[];
      final openedApps = <String>[];

      final router = ShellActivationRouter(
        readState: () => const ShellRoutingState(
          currentBrain: 'brain-1',
          isDesktopRoot: true,
        ),
        sendAct: (_, _) async => null,
      );
      router.attachDesktop(
        DesktopActivationDelegate(
          findOpenWindow: (_) => null,
          focusWindow: (_) {},
          openApp: (appId) async => openedApps.add(appId),
          onShowDesktopCleared: () {},
          onWindowNavigated: ({windowId, appId}) {},
          requestShellOperation: (_, _, _) async {},
          onChatNavigate: ({required mode, threadId, section}) {
            navigated.add((mode, threadId, section));
          },
        ),
      );

      await router.activate(
        const OpenWindowActivation(
          uri: 'os://window/open?app=ino&args=%7B%22threadId%22%3A%22dm-sam-42%22%7D',
        ),
      );
      expect(openedApps, contains('ino'));
      expect(navigated.last, ('thread', 'dm-sam-42', null));

      await router.launchOrFocusApp('ino', openInput: 'room-design-7');
      expect(navigated.last, ('thread', 'room-design-7', null));

      await router.activate(
        const OpenWindowActivation(
          uri: 'os://window/open?app=friends&section=requests',
        ),
      );
      expect(navigated.last, ('people', null, 'requests'));
    });
  });
}
