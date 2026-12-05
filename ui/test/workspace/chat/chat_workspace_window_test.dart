import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/call_summary_card.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/chat_call_coordinator.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/chat_workspace_client.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/chat_workspace_controller.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/chat_workspace_window.dart';
import 'package:intochat_os_flutter_shell/workspace/friends/friends_client.dart';
import 'package:intochat_os_flutter_shell/workspace/friends/friends_controller.dart';

class _FakeChatClient implements ChatWorkspaceClient {
  _FakeChatClient({
    required this.shelf,
    required this.pages,
    this.throwOnThread,
  });

  ChatShelfDto shelf;
  final Map<String, ChatThreadPageDto> pages;
  Object? throwOnThread;
  final List<String> log = [];
  final shelfChanges = StreamController<Map<String, dynamic>>.broadcast();
  final convChanges = StreamController<Map<String, dynamic>>.broadcast();
  final deltas = StreamController<Map<String, dynamic>>.broadcast();
  final typing = StreamController<Map<String, dynamic>>.broadcast();

  @override
  Future<ChatShelfDto> getShelf({bool includeArchived = false}) async {
    log.add('GetShelf:$includeArchived');
    return shelf;
  }

  @override
  Future<ChatThreadPageDto> getThread(
    String threadId, {
    int sinceRevision = 0,
  }) async {
    log.add('GetThread:$threadId');
    if (throwOnThread != null) throw throwOnThread!;
    return pages[threadId] ??
        ChatThreadPageDto(
          thread: ChatShelfThreadDto(
            threadId: threadId,
            kind: ChatThreadKind.ino,
            title: threadId,
          ),
        );
  }

  @override
  Future<ChatPresenceDto> getPresence(String threadId) async =>
      ChatPresenceDto(threadId: threadId);

  @override
  Future<ChatEntryDto?> sendMessage(
    String threadId,
    String text, {
    String? model,
    List<Map<String, dynamic>>? attachments,
    String? clientMessageId,
    String? replyToEntryId,
  }) async {
    log.add('SendMessage:$threadId:$text:${model ?? ''}');
    final entry = ChatEntryDto(
      id: 'srv-${log.length}',
      kind: ChatEntryKind.message,
      role: 'user',
      isSelf: true,
      text: text,
      clientMessageId: clientMessageId,
    );
    final existing = pages[threadId];
    if (existing != null) {
      pages[threadId] = existing.copyWith(
        entries: [...existing.entries, entry],
      );
    }
    return entry;
  }

  @override
  Future<void> editMessage(
    String threadId,
    String entryId,
    String text,
  ) async {}
  @override
  Future<void> deleteMessage(String threadId, String entryId) async {}
  @override
  Future<void> reactMessage(
    String threadId,
    String entryId,
    String reaction,
  ) async {}
  @override
  Future<void> stopRun(String threadId) async {
    log.add('StopRun:$threadId');
  }

  @override
  Future<void> regenerateReply(String threadId, String replyEntryId) async {
    log.add('RegenerateReply:$threadId:$replyEntryId');
  }

  @override
  Future<ChatShelfThreadDto> createInoSession({
    String? title,
    String? model,
  }) async {
    log.add('CreateInoSession:${title ?? ''}');
    const created = ChatShelfThreadDto(
      threadId: 'ino-created',
      kind: ChatThreadKind.ino,
      title: 'Fresh chat',
    );
    pages[created.threadId] = const ChatThreadPageDto(thread: created);
    return created;
  }

  @override
  Future<ChatShelfThreadDto> createDm(String peerAccountOrHandle) async {
    log.add('CreateDm:$peerAccountOrHandle');
    const dm = ChatShelfThreadDto(
      threadId: 'dm-sam',
      kind: ChatThreadKind.dm,
      title: 'Sam Rivera',
      peerHandle: 'sam',
      online: true,
      canCall: true,
    );
    pages[dm.threadId] ??= const ChatThreadPageDto(thread: dm, canCall: true);
    return dm;
  }

  @override
  Future<ChatShelfThreadDto> createRoom(
    String title, {
    List<String> memberAccounts = const [],
    bool includeIno = true,
  }) async {
    log.add('CreateRoom:$title');
    final room = ChatShelfThreadDto(
      threadId: 'room-new',
      kind: ChatThreadKind.room,
      title: title,
      memberCount: 2,
    );
    pages[room.threadId] = ChatThreadPageDto(thread: room);
    return room;
  }

  @override
  Future<void> openThread(String threadId) async {}
  @override
  Future<void> renameThread(String threadId, String title) async {
    log.add('RenameThread:$threadId:$title');
  }

  @override
  Future<void> archiveThread(String threadId) async {
    log.add('ArchiveThread:$threadId');
  }

  @override
  Future<void> restoreThread(String threadId) async {
    log.add('RestoreThread:$threadId');
  }

  @override
  Future<int> clearTodaySessions() async {
    log.add('ClearTodaySessions');
    return 1;
  }

  @override
  Future<void> setFavourite(String threadId, bool favourite) async {}
  @override
  Future<void> setPinned(String threadId, bool pinned) async {
    log.add('SetPinned:$threadId:$pinned');
  }

  @override
  Future<void> setFolder(String threadId, String? folder) async {}
  @override
  Future<void> markRead(String threadId, int revision) async {
    log.add('MarkRead:$threadId:$revision');
  }

  @override
  Future<void> leaveThread(String threadId) async {}
  @override
  Future<void> selectModel(
    String threadId,
    String model, {
    bool makeDefault = false,
  }) async {
    log.add('SelectModel:$threadId:$model:$makeDefault');
  }

  @override
  Future<void> setTyping(String threadId, bool isTyping) async {}
  @override
  Future<void> heartbeatPresence(String threadId) async {}

  @override
  Stream<Map<String, dynamic>> watchShelfChanges() => shelfChanges.stream;
  @override
  Stream<Map<String, dynamic>> watchConversationChanged(String threadId) =>
      convChanges.stream;
  @override
  Stream<Map<String, dynamic>> watchTextDelta(String threadId) => deltas.stream;
  @override
  Stream<Map<String, dynamic>> watchTyping(String threadId) => typing.stream;

  void dispose() {
    unawaited(shelfChanges.close());
    unawaited(convChanges.close());
    unawaited(deltas.close());
    unawaited(typing.close());
  }
}

class _FakeFriendsClient implements FriendsClient {
  final changes = StreamController<Map<String, dynamic>>.broadcast();

  @override
  Future<FriendsDirectoryDto> getDirectory() async => const FriendsDirectoryDto(
    ownHandle: 'vhorb',
    ownDisplayName: 'Vhorb',
    friends: [
      FriendEntryDto(
        account: 'acct-sam',
        handle: 'sam',
        displayName: 'Sam Rivera',
        brainId: 'brain-sam',
        dmConversationId: 'dm-sam',
        online: true,
      ),
    ],
    incomingRequests: [
      FriendRequestDto(
        requestId: 'req-1',
        fromAccount: 'acct-maya',
        fromBrain: 'brain-maya',
        fromHandle: 'maya',
        fromName: 'Maya Chen',
        toAccount: 'acct-vhorb',
        toBrain: 'brain-vhorb',
        toHandle: 'vhorb',
      ),
    ],
  );

  @override
  Future<ActiveFriendCodeDto> mintShortCode() async =>
      const ActiveFriendCodeDto(code: 'ABCD-1234-EFGH');
  @override
  Future<void> revokeCode(String code) async {}
  @override
  Future<FriendEntryDto> redeemCode(String code) async =>
      const FriendEntryDto(account: 'a', handle: 'a', displayName: 'A');
  @override
  Future<FriendHandleLookupDto> lookupHandle(String handle) async =>
      FriendHandleLookupDto(handle: handle, found: false);
  @override
  Future<FriendRequestDto> sendFriendRequest(
    String handle, {
    String? note,
  }) async => const FriendRequestDto(
    requestId: 'r',
    fromAccount: 'a',
    fromBrain: 'b',
    fromHandle: 'a',
    fromName: 'A',
    toAccount: 'c',
    toBrain: 'd',
    toHandle: 'c',
  );
  @override
  Future<FriendEntryDto> acceptFriendRequest(String requestId) async =>
      const FriendEntryDto(account: 'a', handle: 'a', displayName: 'A');
  @override
  Future<void> declineFriendRequest(String requestId) async {}
  @override
  Future<void> cancelFriendRequest(String requestId) async {}
  @override
  Future<void> unfriend(String account) async {}
  @override
  Stream<Map<String, dynamic>> watchChanges() => changes.stream;

  void dispose() => unawaited(changes.close());
}

_FakeChatClient _buildSampleClient({Object? throwOnThread}) {
  final models = [
    ModelChoice.fromJson({
      'id': 'claude-sonnet-4',
      'label': 'Claude Sonnet 4',
      'provider': 'Anthropic',
      'icon': 'anthropic',
      'available': true,
      'local': false,
    }),
    ModelChoice.fromJson({
      'id': 'gemma4:12b',
      'label': 'Gemma 4 12B',
      'provider': 'Ollama',
      'icon': 'ollama',
      'available': false,
      'local': true,
      'note': 'Ollama is not running',
    }),
  ];

  const mainThread = ChatShelfThreadDto(
    threadId: 'main',
    kind: ChatThreadKind.ino,
    title: 'Ino',
    isMain: true,
    pinned: true,
    canCall: true,
  );
  const todayThread = ChatShelfThreadDto(
    threadId: 'ino-today',
    kind: ChatThreadKind.ino,
    title: 'Launch checklist',
    preview: 'All checks green',
    canCall: true,
  );
  const dmSam = ChatShelfThreadDto(
    threadId: 'dm-sam',
    kind: ChatThreadKind.dm,
    title: 'Sam Rivera',
    peerHandle: 'sam',
    online: true,
    canCall: true,
  );
  const noCallRoom = ChatShelfThreadDto(
    threadId: 'room-quiet',
    kind: ChatThreadKind.room,
    title: 'Quiet announcements',
    memberCount: 5,
    canCall: false,
  );
  const archivedThread = ChatShelfThreadDto(
    threadId: 'ino-old',
    kind: ChatThreadKind.ino,
    title: 'Archived brainstorm',
    preview: 'Earlier notes',
    archived: true,
  );

  return _FakeChatClient(
    throwOnThread: throwOnThread,
    shelf: ChatShelfDto(
      activeThreadId: 'main',
      defaultModel: 'claude-sonnet-4',
      defaultModelLabel: 'Claude Sonnet 4',
      defaultProviderIcon: 'anthropic',
      models: models,
      archivedCount: 1,
      pendingFriendRequestCount: 1,
      threads: const [
        mainThread,
        todayThread,
        dmSam,
        noCallRoom,
        archivedThread,
      ],
    ),
    pages: {
      'main': ChatThreadPageDto(
        thread: mainThread,
        activeModel: 'claude-sonnet-4',
        activeModelLabel: 'Claude Sonnet 4',
        activeProviderIcon: 'anthropic',
        models: models,
        canCall: true,
        entries: const [
          ChatEntryDto(
            id: 'e-1',
            kind: ChatEntryKind.message,
            role: 'user',
            isSelf: true,
            text: 'Summarize our design sprint.',
          ),
          ChatEntryDto(
            id: 'e-2',
            kind: ChatEntryKind.message,
            role: 'assistant',
            isIno: true,
            text:
                'Warm Ink & Paper parity is complete across Chat and Friends.',
            modelLabel: 'Claude Sonnet 4',
          ),
          ChatEntryDto(
            id: 'e-call-1',
            kind: ChatEntryKind.callSummary,
            role: 'system',
            text: '',
            callSummary: CallSummaryDto(
              callId: 'call-1',
              mode: 'audio',
              durationSeconds: 7,
              participantCount: 2,
              transcript: [
                CallTranscriptLineDto(
                  speaker: 'You',
                  text: 'Hi, can you hear me?',
                ),
                CallTranscriptLineDto(
                  speaker: 'Ino',
                  text: 'Yes, loud and clear.',
                ),
              ],
            ),
          ),
        ],
      ),
      'dm-sam': const ChatThreadPageDto(
        thread: dmSam,
        canCall: true,
        entries: [
          ChatEntryDto(
            id: 'dm-1',
            kind: ChatEntryKind.message,
            role: 'peer',
            senderName: 'Sam Rivera',
            text: 'Ready for the review!',
          ),
        ],
      ),
      'room-quiet': const ChatThreadPageDto(
        thread: noCallRoom,
        canCall: false,
        entries: [],
      ),
    },
  );
}

Widget _wrap({
  required Widget child,
  required Brightness brightness,
  Size size = const Size(1040, 680),
}) {
  return MaterialApp(
    theme: UiTheme.intochat(brightness),
    home: MediaQuery(
      data: MediaQueryData(size: size),
      child: Scaffold(
        body: SizedBox(width: size.width, height: size.height, child: child),
      ),
    ),
  );
}

void main() {
  group('ChatWorkspaceWindow', () {
    for (final brightness in [Brightness.light, Brightness.dark]) {
      testWidgets(
        'renders cleanly with zero overflow in ${brightness.name} mode at 640x420',
        (tester) async {
          tester.view.physicalSize = const Size(640, 420);
          tester.view.devicePixelRatio = 1.0;
          addTearDown(tester.view.reset);

          final chatClient = _buildSampleClient();
          final friendsClient = _FakeFriendsClient();
          final controller = ChatWorkspaceController(
            client: chatClient,
            friendsController: FriendsController(client: friendsClient),
            enablePresenceHeartbeat: false,
          );
          await controller.initialize();
          addTearDown(() {
            controller.dispose();
            chatClient.dispose();
            friendsClient.dispose();
          });

          await tester.pumpWidget(
            _wrap(
              brightness: brightness,
              size: const Size(640, 420),
              child: ChatWorkspaceWindow(
                controller: controller,
                callCoordinator: ChatCallCoordinator(),
              ),
            ),
          );
          await tester.pumpAndSettle();

          expect(tester.takeException(), isNull);
          // Visible composer Model Pill (not hidden behind ellipsis)
          expect(
            find.byKey(const ValueKey('chat-composer-model-pill')),
            findsOneWidget,
          );
          expect(find.text('Claude Sonnet 4'), findsAtLeastNWidgets(1));
          // Single unified voice control in composer (no twin mics)
          expect(
            find.byKey(const ValueKey('chat-composer-voice-btn')),
            findsOneWidget,
          );
        },
      );
    }

    testWidgets(
      'deduplicates Ino/Today sidebar, gates CanCall buttons, toggles CallSummaryCard, and switches Chat <-> People & Friends <-> History',
      (tester) async {
        tester.view.physicalSize = const Size(1080, 720);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.reset);

        final chatClient = _buildSampleClient();
        final friendsClient = _FakeFriendsClient();
        final controller = ChatWorkspaceController(
          client: chatClient,
          friendsController: FriendsController(client: friendsClient),
          enablePresenceHeartbeat: false,
        );
        await controller.initialize();
        addTearDown(() {
          controller.dispose();
          chatClient.dispose();
          friendsClient.dispose();
        });

        await tester.pumpWidget(
          _wrap(
            brightness: Brightness.light,
            size: const Size(1080, 720),
            child: ChatWorkspaceWindow(
              controller: controller,
              callCoordinator: ChatCallCoordinator(),
            ),
          ),
        );
        await tester.pumpAndSettle();

        // Sidebar shows main Ino ONCE (never duplicated in Today)
        expect(
          find.byKey(const ValueKey('sidebar-thread:main')),
          findsOneWidget,
        );
        expect(
          find.byKey(const ValueKey('sidebar-thread:ino-today')),
          findsOneWidget,
        );
        expect(
          find.byKey(const ValueKey('sidebar-thread:dm-sam')),
          findsOneWidget,
        );

        // CallSummaryCard renders tabular duration & collapsible transcript (zero emoji)
        expect(find.byType(CallSummaryCard), findsOneWidget);
        expect(find.textContaining('7s · 2 participants'), findsOneWidget);
        expect(find.text('Transcript (2 lines)'), findsOneWidget);
        expect(find.text('Hi, can you hear me?'), findsNothing);
        await tester.tap(
          find.byKey(const ValueKey('call-transcript-toggle:call-1')),
        );
        await tester.pumpAndSettle();
        expect(find.text('Hi, can you hear me?'), findsOneWidget);

        // CanCall-gated header buttons: visible on Ino, hidden on Quiet announcements room
        expect(
          find.byKey(const ValueKey('chat-header-voice-call-btn')),
          findsOneWidget,
        );
        expect(
          find.byKey(const ValueKey('chat-header-video-call-btn')),
          findsOneWidget,
        );

        await tester.tap(
          find.byKey(const ValueKey('sidebar-thread:room-quiet')),
        );
        await tester.pumpAndSettle();
        expect(
          tester
              .widget<Text>(find.byKey(const ValueKey('chat-header-title')))
              .data,
          'Quiet announcements',
        );
        expect(
          find.byKey(const ValueKey('chat-header-voice-call-btn')),
          findsNothing,
        );
        expect(
          find.byKey(const ValueKey('chat-header-video-call-btn')),
          findsNothing,
        );

        // Switch to integrated People & Friends and open DM from friend row
        await tester.tap(find.byKey(const ValueKey('sidebar-footer-people')));
        await tester.pumpAndSettle();
        expect(
          find.byKey(const ValueKey('chat-integrated-friends-panel')),
          findsOneWidget,
        );
        expect(find.text('Friends'), findsOneWidget);

        await tester.tap(find.text('Message').first);
        await tester.pumpAndSettle();
        expect(find.byKey(const ValueKey('chat-thread-view')), findsOneWidget);
        expect(find.text('Ready for the review!'), findsOneWidget);

        // Switch to History and restore archived chat
        await tester.tap(find.byKey(const ValueKey('sidebar-footer-history')));
        await tester.pumpAndSettle();
        expect(find.byKey(const ValueKey('chat-history-view')), findsOneWidget);
        expect(find.text('Archived brainstorm'), findsOneWidget);
        await tester.tap(find.byKey(const ValueKey('restore-thread:ino-old')));
        await tester.pumpAndSettle();
        expect(chatClient.log, contains('RestoreThread:ino-old'));
      },
    );

    testWidgets(
      'sanitizes 4 KB HTTP 500 stack trace into bounded FriendlyErrorBanner with zero overflow at 640x420',
      (tester) async {
        tester.view.physicalSize = const Size(640, 420);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.reset);

        final hugeError =
            'POST /ai/calls/start failed: 500\n'
            'HEADERS ====\nAuthorization: Bearer top-secret\n'
            '${'   at IntoChat.ChatWorkspace.GetThread() in /src/Chat.cs:line 88\n' * 65}';
        final chatClient = _buildSampleClient(
          throwOnThread: StateError(hugeError),
        );
        final friendsClient = _FakeFriendsClient();
        final controller = ChatWorkspaceController(
          client: chatClient,
          friendsController: FriendsController(client: friendsClient),
          enablePresenceHeartbeat: false,
        );
        await controller.initialize();
        addTearDown(() {
          controller.dispose();
          chatClient.dispose();
          friendsClient.dispose();
        });

        await tester.pumpWidget(
          _wrap(
            brightness: Brightness.light,
            size: const Size(640, 420),
            child: ChatWorkspaceWindow(
              controller: controller,
              callCoordinator: ChatCallCoordinator(),
            ),
          ),
        );
        await tester.pumpAndSettle();

        expect(tester.takeException(), isNull);
        expect(
          find.byKey(const ValueKey('chat-thread-error-banner')),
          findsOneWidget,
        );
        expect(find.textContaining('HEADERS ===='), findsNothing);
        expect(find.textContaining('ChatWorkspace.GetThread'), findsNothing);
      },
    );
  });
}
