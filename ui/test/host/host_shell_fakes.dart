import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/host/windowing/host_window_manager.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/chat_workspace_client.dart';

class FakeHostWindowBackend implements HostWindowBackend {
  final List<({String appId, String title, String viewportUri})> opened = [];
  final List<String> focused = [];
  final List<String> closed = [];

  @override
  Future<bool> openNativeWindow({
    required String appId,
    required String title,
    required String viewportUri,
  }) async {
    opened.add((appId: appId, title: title, viewportUri: viewportUri));
    return true;
  }

  @override
  Future<bool> focusNativeWindow(String appId) async {
    focused.add(appId);
    return true;
  }

  @override
  Future<void> closeNativeWindow(String appId) async {
    closed.add(appId);
  }
}

class FakeHostChatClient extends Fake implements ChatWorkspaceClient {
  FakeHostChatClient(this.shelf);

  final ChatShelfDto shelf;
  int createSessionCalls = 0;

  @override
  Future<ChatShelfDto> getShelf({bool includeArchived = false}) async => shelf;

  @override
  Stream<Map<String, dynamic>> watchShelfChanges() => const Stream.empty();

  @override
  Stream<Map<String, dynamic>> watchConversationChanged(String threadId) =>
      const Stream.empty();

  @override
  Stream<Map<String, dynamic>> watchTyping(String threadId) =>
      const Stream.empty();

  @override
  Stream<Map<String, dynamic>> watchTextDelta(String threadId) =>
      const Stream.empty();

  Stream<Map<String, dynamic>> watchRunState(String threadId) =>
      const Stream.empty();

  @override
  Future<void> markRead(String threadId, int revision) async {}

  @override
  Future<void> heartbeatPresence(String threadId) async {}

  @override
  Future<ChatThreadPageDto> getThread(
    String threadId, {
    int sinceRevision = 0,
  }) async => ChatThreadPageDto(
    thread: ChatShelfThreadDto(
      threadId: threadId,
      title: 'Chat',
      kind: ChatThreadKind.ino,
    ),
    entries: const [],
    revision: 1,
  );

  @override
  Future<ChatShelfThreadDto> createInoSession({
    String? title,
    String? model,
  }) async {
    createSessionCalls++;
    return ChatShelfThreadDto(
      threadId: 'session-$createSessionCalls',
      title: title ?? 'New Session',
      kind: ChatThreadKind.ino,
    );
  }
}

Widget wrapWarmPaperScaffold(Widget child) => MaterialApp(
  home: UiSeedThemeScope(
    seeds: UiThemeSeeds.warmPaper,
    child: Scaffold(body: child),
  ),
);

Future<void> sendControlCombo(
  WidgetTester tester,
  LogicalKeyboardKey key, {
  bool shift = false,
}) async {
  await tester.sendKeyDownEvent(LogicalKeyboardKey.controlLeft);
  if (shift) await tester.sendKeyDownEvent(LogicalKeyboardKey.shiftLeft);
  await tester.sendKeyDownEvent(key);
  await tester.sendKeyUpEvent(key);
  if (shift) await tester.sendKeyUpEvent(LogicalKeyboardKey.shiftLeft);
  await tester.sendKeyUpEvent(LogicalKeyboardKey.controlLeft);
  await tester.pump();
}
