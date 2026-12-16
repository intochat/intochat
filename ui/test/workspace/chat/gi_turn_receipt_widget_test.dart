import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/chat_call_coordinator.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/chat_thread_view.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/chat_workspace_client.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/chat_workspace_controller.dart';

class _ReceiptFakeChatClient implements ChatWorkspaceClient {
  _ReceiptFakeChatClient(this.page);

  final ChatThreadPageDto page;
  final _shelfChanges = StreamController<Map<String, dynamic>>.broadcast();
  final _convChanges = StreamController<Map<String, dynamic>>.broadcast();
  final _deltas = StreamController<Map<String, dynamic>>.broadcast();
  final _typing = StreamController<Map<String, dynamic>>.broadcast();

  @override
  Future<ChatShelfDto> getShelf({bool includeArchived = false}) async =>
      ChatShelfDto(
        activeThreadId: page.thread.threadId,
        threads: [page.thread],
      );

  @override
  Future<ChatThreadPageDto> getThread(
    String threadId, {
    int sinceRevision = 0,
  }) async => page;

  @override
  Future<void> sendMessage(
    String threadId,
    String text, {
    String? model,
    List<Map<String, dynamic>>? attachments,
    String? clientMessageId,
    String? replyToEntryId,
  }) async {}

  @override
  Future<void> stopRun(String threadId) async {}

  @override
  Future<void> regenerateReply(String threadId, String replyEntryId) async {}

  @override
  Future<ChatShelfThreadDto> createInoSession({
    String? title,
    String? model,
  }) async => page.thread;

  @override
  Future<ChatShelfThreadDto> createDm(String peerAccountOrHandle) async =>
      page.thread;

  @override
  Future<ChatShelfThreadDto> createRoom(
    String title, {
    List<String> memberAccounts = const [],
    bool includeIno = true,
  }) async => page.thread;

  @override
  Future<void> addMembers(String threadId, List<String> accounts) async {}

  @override
  Future<void> removeMember(String threadId, String account) async {}

  @override
  Future<void> openThread(String threadId) async {}

  @override
  Future<void> renameThread(String threadId, String title) async {}

  @override
  Future<void> archiveThread(String threadId) async {}

  @override
  Future<void> restoreThread(String threadId) async {}

  @override
  Future<int> clearTodaySessions() async => 0;

  @override
  Future<void> setFavourite(String threadId, bool favourite) async {}

  @override
  Future<void> setPinned(String threadId, bool pinned) async {}

  @override
  Future<void> markRead(String threadId, int revision) async {}

  @override
  Future<void> leaveThread(String threadId) async {}

  @override
  Future<void> selectModel(
    String threadId,
    String model, {
    bool makeDefault = false,
  }) async {}

  @override
  Future<void> setTyping(String threadId, bool isTyping) async {}

  @override
  Future<void> heartbeatPresence(String threadId) async {}

  @override
  Stream<Map<String, dynamic>> watchShelfChanges() => _shelfChanges.stream;

  @override
  Stream<Map<String, dynamic>> watchConversationChanged(String threadId) =>
      _convChanges.stream;

  @override
  Stream<Map<String, dynamic>> watchTextDelta(String threadId) =>
      _deltas.stream;

  @override
  Stream<Map<String, dynamic>> watchTyping(String threadId) => _typing.stream;

  void dispose() {
    unawaited(_shelfChanges.close());
    unawaited(_convChanges.close());
    unawaited(_deltas.close());
    unawaited(_typing.close());
  }
}

Widget _wrap({
  required Widget child,
  Brightness brightness = Brightness.light,
  Size size = const Size(800, 600),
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
  group('GiTurnReceiptDto JSON deserialization', () {
    test('deserializes System-1 fast-path receipt with all fields', () {
      final entry = ChatEntryDto.fromJson({
        'entryId': 'e-sys1',
        'role': 'assistant',
        'authorId': 'ino',
        'authorName': 'Ino',
        'text': 'Orleans grain should use single-writer state.',
        'at': '2026-12-16T17:00:00Z',
        'modelId': 'anthropic/claude-sonnet-4',
        'giReceipt': {
          'turnId': 'turn-sys1-001',
          'timestampUtc': '2026-12-16T17:00:00Z',
          'usedSystemOneFastPath': true,
          'executionPath': 'system-1-fast-path',
          'decisionGateMode': 'FastRoute',
          'activeVennHeadId': 'codebase-guardian',
          'selectedRoute': 'use-orleans-grain-single-writer',
          'confidence': 0.94,
          'gateLatencyMs': 3.5,
          'wokenZettelCount': 2,
          'wokenZettelIds': ['zettel-orleans-01', 'zettel-grain-02'],
          'storedEntityIds': ['entity-grain-writer'],
          'estimatedTokensOffloaded': 640,
          'activeSkillIds': ['skill-arch-review', 'skill-orleans'],
          'outcomeStatus': 'Positive',
          'triggeredRecompile': true,
          'autoCompileVersion': 4,
        },
      });

      final receipt = entry.giReceipt;
      expect(receipt, isNotNull);
      expect(receipt!.turnId, 'turn-sys1-001');
      expect(
        receipt.timestampUtc,
        DateTime.parse('2026-12-16T17:00:00Z').toUtc(),
      );
      expect(receipt.usedSystemOneFastPath, isTrue);
      expect(receipt.executionPath, 'system-1-fast-path');
      expect(receipt.decisionGateMode, 'FastRoute');
      expect(receipt.activeVennHeadId, 'codebase-guardian');
      expect(receipt.selectedRoute, 'use-orleans-grain-single-writer');
      expect(receipt.confidence, closeTo(0.94, 0.0001));
      expect(receipt.gateLatencyMs, closeTo(3.5, 0.0001));
      expect(receipt.wokenZettelCount, 2);
      expect(receipt.wokenZettelIds, ['zettel-orleans-01', 'zettel-grain-02']);
      expect(receipt.storedEntityIds, ['entity-grain-writer']);
      expect(receipt.estimatedTokensOffloaded, 640);
      expect(receipt.activeSkillIds, ['skill-arch-review', 'skill-orleans']);
      expect(receipt.outcomeStatus, 'Positive');
      expect(receipt.triggeredRecompile, isTrue);
      expect(receipt.autoCompileVersion, 4);

      final roundtripped = GiTurnReceiptDto.fromJson(receipt.toJson());
      expect(roundtripped.turnId, receipt.turnId);
      expect(roundtripped.usedSystemOneFastPath, isTrue);
      expect(roundtripped.activeVennHeadId, 'codebase-guardian');
      expect(roundtripped.autoCompileVersion, 4);
    });

    test('deserializes System-2 assisted receipt and null when absent', () {
      final sys2Entry = ChatEntryDto.fromJson({
        'entryId': 'e-sys2',
        'role': 'assistant',
        'authorId': 'ino',
        'authorName': 'Ino',
        'text': 'Falling back to full reasoning.',
        'giReceipt': {
          'turnId': 'turn-sys2-002',
          'timestampUtc': '2026-12-16T17:01:00Z',
          'usedSystemOneFastPath': false,
          'executionPath': 'system-2-assisted',
          'decisionGateMode': 'Abstain',
          'activeVennHeadId': null,
          'selectedRoute': 'none',
          'confidence': 0.31,
          'gateLatencyMs': 18.0,
          'wokenZettelCount': 1,
          'wokenZettelIds': ['zettel-fallback-99'],
          'storedEntityIds': <String>[],
          'estimatedTokensOffloaded': 120,
          'activeSkillIds': <String>[],
          'outcomeStatus': 'Pending',
          'triggeredRecompile': false,
          'autoCompileVersion': 0,
        },
      });

      final r = sys2Entry.giReceipt;
      expect(r, isNotNull);
      expect(r!.usedSystemOneFastPath, isFalse);
      expect(r.executionPath, 'system-2-assisted');
      expect(r.decisionGateMode, 'Abstain');
      expect(r.activeVennHeadId, isNull);
      expect(r.selectedRoute, 'none');
      expect(r.wokenZettelCount, 1);
      expect(r.wokenZettelIds, ['zettel-fallback-99']);
      expect(r.estimatedTokensOffloaded, 120);
      expect(r.outcomeStatus, 'Pending');
      expect(r.triggeredRecompile, isFalse);

      final noReceiptEntry = ChatEntryDto.fromJson({
        'entryId': 'e-plain',
        'role': 'assistant',
        'authorId': 'ino',
        'authorName': 'Ino',
        'text': 'Plain reply',
      });
      expect(noReceiptEntry.giReceipt, isNull);
    });
  });

  group('UiAssistantMessage & ChatThreadView GI Receipt rendering', () {
    testWidgets(
      'UiAssistantMessage renders compact GI Receipt chip and expands on tap',
      (tester) async {
        const receipt = UiGiTurnReceipt(
          turnId: 'turn-widget-1',
          usedSystemOneFastPath: true,
          executionPath: 'system-1-fast-path',
          decisionGateMode: 'FastRoute',
          activeVennHeadId: 'codebase-guardian',
          selectedRoute: 'use-orleans-grain-single-writer',
          confidence: 0.92,
          gateLatencyMs: 4.2,
          wokenZettelCount: 2,
          wokenZettelIds: ['zettel-101', 'zettel-202'],
          storedEntityIds: ['entity-silo-host'],
          estimatedTokensOffloaded: 512,
          activeSkillIds: ['skill-dotnet-perf'],
          outcomeStatus: 'Positive',
          triggeredRecompile: true,
          autoCompileVersion: 7,
        );

        await tester.pumpWidget(
          _wrap(
            size: const Size(360, 540),
            child: const SingleChildScrollView(
              child: UiAssistantMessage(
                model: 'Claude Sonnet 4',
                giReceipt: receipt,
                body: Text('Use single-writer grain state.'),
              ),
            ),
          ),
        );
        await tester.pumpAndSettle();

        expect(tester.takeException(), isNull);
        expect(find.text('System-1'), findsOneWidget);
        expect(
          find.text('codebase-guardian -> use-orleans-grain-single-writer'),
          findsOneWidget,
        );
        expect(find.text('2 Zettels'), findsOneWidget);
        expect(find.text('4.2 ms'), findsOneWidget);
        expect(find.text('512 tokens offloaded'), findsOneWidget);
        expect(find.text('Positive'), findsOneWidget);
        expect(find.text('v7'), findsOneWidget);

        // Expanded details are initially collapsed
        expect(find.text('zettel-101'), findsNothing);
        expect(find.text('entity-silo-host'), findsNothing);
        expect(find.text('skill-dotnet-perf'), findsNothing);

        // Tap to expand
        await tester.tap(
          find.byKey(const ValueKey('gi-receipt-toggle:turn-widget-1')),
        );
        await tester.pumpAndSettle();

        expect(tester.takeException(), isNull);
        expect(
          find.byKey(const ValueKey('gi-receipt-details:turn-widget-1')),
          findsOneWidget,
        );
        expect(find.text('zettel-101'), findsOneWidget);
        expect(find.text('zettel-202'), findsOneWidget);
        expect(find.text('entity-silo-host'), findsOneWidget);
        expect(find.text('skill-dotnet-perf'), findsOneWidget);
        expect(find.textContaining('Recompiled (v7)'), findsOneWidget);

        // Tap again to collapse
        await tester.tap(
          find.byKey(const ValueKey('gi-receipt-toggle:turn-widget-1')),
        );
        await tester.pumpAndSettle();
        expect(find.text('zettel-101'), findsNothing);
      },
    );

    testWidgets(
      'ChatThreadView renders System-1 and System-2 GI receipts without duplicate keys or overflow',
      (tester) async {
        tester.view.physicalSize = const Size(640, 480);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.reset);

        const thread = ChatShelfThreadDto(
          threadId: 'main',
          kind: ChatThreadKind.ino,
          title: 'Ino',
          isMain: true,
        );

        const page = ChatThreadPageDto(
          thread: thread,
          activeModel: 'claude-sonnet-4',
          activeModelLabel: 'Claude Sonnet 4',
          entries: [
            ChatEntryDto(
              id: 'm-user-1',
              kind: ChatEntryKind.message,
              role: 'user',
              isSelf: true,
              text: 'Check grain concurrency.',
            ),
            ChatEntryDto(
              id: 'm-ino-1',
              kind: ChatEntryKind.message,
              role: 'assistant',
              isIno: true,
              text: 'Single-writer grain confirmed.',
              modelLabel: 'Claude Sonnet 4',
              giReceipt: GiTurnReceiptDto(
                turnId: 'turn-a',
                usedSystemOneFastPath: true,
                executionPath: 'system-1-fast-path',
                decisionGateMode: 'FastRoute',
                activeVennHeadId: 'codebase-guardian',
                selectedRoute: 'use-orleans-grain-single-writer',
                confidence: 0.95,
                gateLatencyMs: 2.0,
                wokenZettelCount: 2,
                wokenZettelIds: ['z-grain-1', 'z-grain-2'],
                storedEntityIds: ['ent-grain'],
                estimatedTokensOffloaded: 420,
                activeSkillIds: ['skill-orleans'],
                outcomeStatus: 'Positive',
                triggeredRecompile: true,
                autoCompileVersion: 3,
              ),
            ),
            ChatEntryDto(
              id: 'm-ino-2',
              kind: ChatEntryKind.message,
              role: 'assistant',
              isIno: true,
              text: 'Here is a deeper synthesis.',
              modelLabel: 'Claude Sonnet 4',
              giReceipt: GiTurnReceiptDto(
                turnId: 'turn-b',
                usedSystemOneFastPath: false,
                executionPath: 'system-2-assisted',
                decisionGateMode: 'Escalate',
                activeVennHeadId: 'arch-planner',
                selectedRoute: 'deep-analysis',
                confidence: 0.61,
                gateLatencyMs: 14.5,
                wokenZettelCount: 1,
                wokenZettelIds: ['z-deep-9'],
                storedEntityIds: ['ent-arch'],
                estimatedTokensOffloaded: 190,
                activeSkillIds: ['skill-synthesis'],
                outcomeStatus: 'Negative',
                triggeredRecompile: false,
                autoCompileVersion: 3,
              ),
            ),
          ],
        );

        final client = _ReceiptFakeChatClient(page);
        final ctrl = ChatWorkspaceController(
          client: client,
          initialThreadId: 'main',
          enablePresenceHeartbeat: false,
        );
        await ctrl.initialize();
        addTearDown(() {
          ctrl.dispose();
          client.dispose();
        });

        await tester.pumpWidget(
          _wrap(
            brightness: Brightness.dark,
            size: const Size(640, 480),
            child: ChatThreadView(
              controller: ctrl,
              callCoordinator: ChatCallCoordinator(),
              showSidebarToggle: false,
              onToggleSidebar: () {},
              onRenameThread: (_) {},
            ),
          ),
        );
        await tester.pumpAndSettle();

        expect(tester.takeException(), isNull);
        expect(find.text('System-1'), findsOneWidget);
        expect(find.text('System-2'), findsOneWidget);
        expect(
          find.text('codebase-guardian -> use-orleans-grain-single-writer'),
          findsOneWidget,
        );
        expect(find.text('arch-planner -> deep-analysis'), findsOneWidget);
        expect(find.text('2 Zettels'), findsOneWidget);
        expect(find.text('1 Zettel'), findsOneWidget);
        expect(find.text('2 ms'), findsOneWidget);
        expect(find.text('14.5 ms'), findsOneWidget);
        expect(find.text('420 tokens offloaded'), findsOneWidget);
        expect(find.text('190 tokens offloaded'), findsOneWidget);
        expect(find.text('Positive'), findsOneWidget);
        expect(find.text('Negative'), findsOneWidget);
        expect(find.text('v3'), findsOneWidget);

        // Expand only the first receipt
        await tester.tap(
          find.byKey(const ValueKey('gi-receipt-toggle:turn-a')),
        );
        await tester.pumpAndSettle();

        expect(tester.takeException(), isNull);
        expect(find.text('z-grain-1'), findsOneWidget);
        expect(find.text('z-grain-2'), findsOneWidget);
        expect(find.text('ent-grain'), findsOneWidget);
        expect(find.text('skill-orleans'), findsOneWidget);
        expect(find.textContaining('Recompiled (v3)'), findsOneWidget);
        expect(find.text('z-deep-9'), findsNothing);
      },
    );

    test('GiTurnReceiptDto.fromJson handles missing fields, null arrays, extremes, and PascalCase', () {
      final empty = GiTurnReceiptDto.fromJson(const {});
      expect(empty.turnId, '');
      expect(empty.timestampUtc, isNull);
      expect(empty.usedSystemOneFastPath, isFalse);
      expect(empty.executionPath, 'system-2-assisted');
      expect(empty.decisionGateMode, 'Abstain');
      expect(empty.activeVennHeadId, isNull);
      expect(empty.selectedRoute, 'none');
      expect(empty.confidence, 0.0);
      expect(empty.gateLatencyMs, 0.0);
      expect(empty.wokenZettelCount, 0);
      expect(empty.wokenZettelIds, isEmpty);
      expect(empty.storedEntityIds, isEmpty);
      expect(empty.estimatedTokensOffloaded, 0);
      expect(empty.activeSkillIds, isEmpty);
      expect(empty.outcomeStatus, 'Pending');
      expect(empty.triggeredRecompile, isFalse);
      expect(empty.autoCompileVersion, 0);

      final nullsAndExtremes = GiTurnReceiptDto.fromJson({
        'turnId': null,
        'timestampUtc': null,
        'usedSystemOneFastPath': false,
        'executionPath': null,
        'decisionGateMode': null,
        'activeVennHeadId': null,
        'selectedRoute': null,
        'confidence': 1.25,
        'gateLatencyMs': 0.004,
        'wokenZettelCount': null,
        'wokenZettelIds': null,
        'storedEntityIds': null,
        'estimatedTokensOffloaded': -42,
        'activeSkillIds': null,
        'outcomeStatus': null,
        'triggeredRecompile': true,
        'autoCompileVersion': 0,
      });
      expect(nullsAndExtremes.wokenZettelIds, isEmpty);
      expect(nullsAndExtremes.storedEntityIds, isEmpty);
      expect(nullsAndExtremes.activeSkillIds, isEmpty);
      expect(nullsAndExtremes.wokenZettelCount, 0);
      expect(nullsAndExtremes.gateLatencyMs, closeTo(0.004, 1e-9));
      expect(nullsAndExtremes.estimatedTokensOffloaded, -42);
      expect(nullsAndExtremes.triggeredRecompile, isTrue);
      expect(nullsAndExtremes.autoCompileVersion, 0);

      final hugeLatencyAndTokens = GiTurnReceiptDto.fromJson({
        'gateLatencyMs': 12345.67,
        'estimatedTokensOffloaded': 999999999,
        'triggeredRecompile': true,
        'autoCompileVersion': 12,
      });
      expect(hugeLatencyAndTokens.gateLatencyMs, closeTo(12345.67, 1e-6));
      expect(hugeLatencyAndTokens.estimatedTokensOffloaded, 999999999);
      expect(hugeLatencyAndTokens.autoCompileVersion, 12);

      final pascalEntry = ChatEntryDto.fromJson({
        'EntryId': 'e-pascal',
        'Role': 'assistant',
        'AuthorId': 'ino',
        'AuthorName': 'Ino',
        'Text': 'PascalCase payload',
        'GiReceipt': {
          'TurnId': 'turn-pascal-1',
          'TimestampUtc': '2026-12-16T18:00:00Z',
          'UsedSystemOneFastPath': true,
          'ExecutionPath': 'system-1-fast-path',
          'DecisionGateMode': 'FastRoute',
          'ActiveVennHeadId': 'codebase-guardian',
          'SelectedRoute': 'reject-swallow-catch',
          'Confidence': 0.88,
          'GateLatencyMs': 0.0,
          'WokenZettelCount': 2,
          'WokenZettelIds': ['z-p1', 'z-p2'],
          'StoredEntityIds': ['ent-p1'],
          'EstimatedTokensOffloaded': 1024,
          'ActiveSkillIds': ['skill-p1'],
          'OutcomeStatus': 'Neutral',
          'TriggeredRecompile': true,
          'AutoCompileVersion': 5,
        },
      });
      final pr = pascalEntry.giReceipt;
      expect(pr, isNotNull);
      expect(pr!.turnId, 'turn-pascal-1');
      expect(pr.usedSystemOneFastPath, isTrue);
      expect(pr.executionPath, 'system-1-fast-path');
      expect(pr.decisionGateMode, 'FastRoute');
      expect(pr.activeVennHeadId, 'codebase-guardian');
      expect(pr.selectedRoute, 'reject-swallow-catch');
      expect(pr.confidence, closeTo(0.88, 1e-6));
      expect(pr.gateLatencyMs, 0.0);
      expect(pr.wokenZettelCount, 2);
      expect(pr.wokenZettelIds, ['z-p1', 'z-p2']);
      expect(pr.storedEntityIds, ['ent-p1']);
      expect(pr.estimatedTokensOffloaded, 1024);
      expect(pr.activeSkillIds, ['skill-p1']);
      expect(pr.outcomeStatus, 'Neutral');
      expect(pr.triggeredRecompile, isTrue);
      expect(pr.autoCompileVersion, 5);

      final malformedEntry = ChatEntryDto.fromJson({
        'entryId': 'e-bad-receipt',
        'role': 'assistant',
        'text': 'Malformed receipt field',
        'giReceipt': 'not-a-map',
      });
      expect(malformedEntry.giReceipt, isNull);
    });

    testWidgets(
      'UiAssistantMessage handles narrow 320px width with long IDs, extreme latencies, outcomes, and rapid taps',
      (tester) async {
        const longHead =
            'codebase-guardian-super-long-venn-head-identifier-exceeding-mobile-width';
        const longRoute =
            'use-orleans-grain-single-writer-pattern-with-strict-persistence-guarantees';
        const longZettel =
            'zettel://graph-b/orleans/single-writer/very-long-zettel-identifier-00000000000000001';
        const longEntity =
            'entity://code-stack-768/very-long-stored-entity-identifier-00000000000000002';
        const longSkill =
            'skill://intochat/codebase-guardian/very-long-skill-identifier-00000000000000003';

        const receipt = UiGiTurnReceipt(
          turnId: 'turn-narrow-1',
          usedSystemOneFastPath: true,
          executionPath: 'system-1-fast-path',
          decisionGateMode: 'FastRoute',
          activeVennHeadId: longHead,
          selectedRoute: longRoute,
          confidence: 0.99,
          gateLatencyMs: 0.004,
          wokenZettelCount: 1,
          wokenZettelIds: [longZettel],
          storedEntityIds: [longEntity],
          estimatedTokensOffloaded: 9999999,
          activeSkillIds: [longSkill],
          outcomeStatus: 'Neutral',
          triggeredRecompile: true,
          autoCompileVersion: 0,
        );

        await tester.pumpWidget(
          _wrap(
            size: const Size(320, 640),
            child: const SingleChildScrollView(
              child: UiAssistantMessage(
                model: 'Claude Sonnet 4',
                giReceipt: receipt,
                body: Text('Narrow layout stress test.'),
              ),
            ),
          ),
        );
        await tester.pumpAndSettle();

        expect(tester.takeException(), isNull);
        expect(find.text('0.0 ms'), findsOneWidget);
        expect(find.text('Neutral'), findsOneWidget);
        expect(find.text('v0'), findsOneWidget);

        // Rapid expand/collapse taps
        final toggle = find.byKey(
          const ValueKey('gi-receipt-toggle:turn-narrow-1'),
        );
        for (var i = 0; i < 6; i++) {
          await tester.tap(toggle);
          await tester.pump(const Duration(milliseconds: 16));
        }
        await tester.pumpAndSettle();
        expect(tester.takeException(), isNull);

        // Expand once more so details & long Zettel/Entity/Skill chips render at 320px
        await tester.tap(toggle);
        await tester.pumpAndSettle();
        expect(tester.takeException(), isNull);
        expect(find.text(longZettel), findsOneWidget);
        expect(find.text(longEntity), findsOneWidget);
        expect(find.text(longSkill), findsOneWidget);
        expect(find.textContaining('Recompiled (v0)'), findsOneWidget);
      },
    );

    testWidgets(
      'UiMessageFrame + UiAssistantMessage at 320px expanded with long Zettel/Entity/Skill IDs',
      (tester) async {
        const longZettel =
            'zettel://graph-b/orleans/single-writer/very-long-zettel-identifier-00000000000000001';
        const receipt = UiGiTurnReceipt(
          turnId: 'turn-frame-320',
          usedSystemOneFastPath: true,
          activeVennHeadId: 'codebase-guardian-super-long-venn-head-identifier',
          selectedRoute: 'use-orleans-grain-single-writer-very-long-route',
          wokenZettelCount: 1,
          wokenZettelIds: [longZettel],
        );

        await tester.pumpWidget(
          _wrap(
            size: const Size(320, 640),
            child: const SingleChildScrollView(
              child: UiMessageFrame(
                isMine: false,
                child: UiAssistantMessage(
                  model: 'Claude Sonnet 4',
                  giReceipt: receipt,
                  body: Text('Frame 320px test.'),
                ),
              ),
            ),
          ),
        );
        await tester.pumpAndSettle();
        expect(tester.takeException(), isNull);

        await tester.tap(
          find.byKey(const ValueKey('gi-receipt-toggle:turn-frame-320')),
        );
        await tester.pumpAndSettle();
        expect(tester.takeException(), isNull);
      },
    );

    testWidgets(
      'ChatThreadView handles duplicate/empty turnIds and all OutcomeStatus values',
      (tester) async {
        tester.view.physicalSize = const Size(480, 1200);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.reset);

        const thread = ChatShelfThreadDto(
          threadId: 'main',
          kind: ChatThreadKind.ino,
          title: 'Ino',
          isMain: true,
        );

        const page = ChatThreadPageDto(
          thread: thread,
          activeModel: 'claude-sonnet-4',
          activeModelLabel: 'Claude Sonnet 4',
          entries: [
            ChatEntryDto(
              id: 'm-ino-empty-1',
              kind: ChatEntryKind.message,
              role: 'assistant',
              isIno: true,
              text: 'Empty turnId 1',
              giReceipt: GiTurnReceiptDto(
                turnId: '',
                gateLatencyMs: 0.0,
                outcomeStatus: 'Pending',
              ),
            ),
            ChatEntryDto(
              id: 'm-ino-empty-2',
              kind: ChatEntryKind.message,
              role: 'assistant',
              isIno: true,
              text: 'Empty turnId 2',
              giReceipt: GiTurnReceiptDto(
                turnId: '',
                gateLatencyMs: 12345.67,
                outcomeStatus: 'Positive',
              ),
            ),
            ChatEntryDto(
              id: 'm-ino-dup-1',
              kind: ChatEntryKind.message,
              role: 'assistant',
              isIno: true,
              text: 'Duplicate turnId 1',
              giReceipt: GiTurnReceiptDto(
                turnId: 'dup-turn',
                usedSystemOneFastPath: true,
                activeVennHeadId: 'codebase-guardian',
                selectedRoute: 'use-orleans-grain-single-writer',
                wokenZettelCount: 1,
                wokenZettelIds: ['z-dup-1'],
                outcomeStatus: 'Negative',
                triggeredRecompile: true,
                autoCompileVersion: 0,
              ),
            ),
            ChatEntryDto(
              id: 'm-ino-dup-2',
              kind: ChatEntryKind.message,
              role: 'assistant',
              isIno: true,
              text: 'Duplicate turnId 2',
              giReceipt: GiTurnReceiptDto(
                turnId: 'dup-turn',
                outcomeStatus: 'Neutral',
                wokenZettelCount: 1,
                wokenZettelIds: ['z-dup-2'],
              ),
            ),
          ],
        );

        final client = _ReceiptFakeChatClient(page);
        final ctrl = ChatWorkspaceController(
          client: client,
          initialThreadId: 'main',
          enablePresenceHeartbeat: false,
        );
        await ctrl.initialize();
        addTearDown(() {
          ctrl.dispose();
          client.dispose();
        });

        await tester.pumpWidget(
          _wrap(
            size: const Size(480, 1200),
            child: ChatThreadView(
              controller: ctrl,
              callCoordinator: ChatCallCoordinator(),
              showSidebarToggle: false,
              onToggleSidebar: () {},
              onRenameThread: (_) {},
            ),
          ),
        );
        await tester.pumpAndSettle();

        expect(tester.takeException(), isNull);
        expect(find.text('0 ms'), findsAtLeastNWidgets(1));
        expect(find.text('12345.7 ms'), findsOneWidget);
        expect(find.text('Pending'), findsOneWidget);
        expect(find.text('Positive'), findsOneWidget);
        expect(find.text('Negative'), findsOneWidget);
        expect(find.text('Neutral'), findsOneWidget);
        expect(find.text('v0'), findsOneWidget);

        // Expand duplicate turnId receipts
        final dupToggles = find.byKey(
          const ValueKey('gi-receipt-toggle:dup-turn'),
        );
        expect(dupToggles, findsNWidgets(2));
        await tester.tap(dupToggles.first);
        await tester.pumpAndSettle();
        expect(tester.takeException(), isNull);
        expect(find.text('z-dup-1'), findsOneWidget);

        await tester.tap(dupToggles.last);
        await tester.pumpAndSettle();
        expect(tester.takeException(), isNull);
        expect(find.text('z-dup-2'), findsOneWidget);
      },
    );

    testWidgets(
      'ChatThreadView at 320px narrow width with long IDs renders without overflow',
      (tester) async {
        tester.view.physicalSize = const Size(320, 640);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.reset);

        const thread = ChatShelfThreadDto(
          threadId: 'main',
          kind: ChatThreadKind.ino,
          title: 'Ino',
          isMain: true,
        );

        const longZettel =
            'zettel://graph-b/very-long-zettel-identifier-for-320px-chat-thread-view-test-12345';

        const page = ChatThreadPageDto(
          thread: thread,
          entries: [
            ChatEntryDto(
              id: 'm-ino-narrow-1',
              kind: ChatEntryKind.message,
              role: 'assistant',
              isIno: true,
              text: 'Narrow 320px reply.',
              giReceipt: GiTurnReceiptDto(
                turnId: 'narrow-turn-1',
                usedSystemOneFastPath: true,
                activeVennHeadId: 'codebase-guardian-very-long-head-name',
                selectedRoute:
                    'use-orleans-grain-single-writer-very-long-route',
                wokenZettelCount: 1,
                wokenZettelIds: [longZettel],
                outcomeStatus: 'Positive',
              ),
            ),
          ],
        );

        final client = _ReceiptFakeChatClient(page);
        final ctrl = ChatWorkspaceController(
          client: client,
          initialThreadId: 'main',
          enablePresenceHeartbeat: false,
        );
        await ctrl.initialize();
        addTearDown(() {
          ctrl.dispose();
          client.dispose();
        });

        await tester.pumpWidget(
          _wrap(
            size: const Size(320, 640),
            child: ChatThreadView(
              controller: ctrl,
              callCoordinator: ChatCallCoordinator(),
              showSidebarToggle: false,
              onToggleSidebar: () {},
              onRenameThread: (_) {},
            ),
          ),
        );
        await tester.pumpAndSettle();
        expect(tester.takeException(), isNull);

        await tester.tap(
          find.byKey(const ValueKey('gi-receipt-toggle:narrow-turn-1')),
        );
        await tester.pumpAndSettle();
        expect(tester.takeException(), isNull);
      },
    );
  });
}
