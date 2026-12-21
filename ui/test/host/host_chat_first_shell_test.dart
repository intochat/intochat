import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/desktop/bar/account_profile_button.dart';
import 'package:intochat_os_flutter_shell/host/host_chat_first_shell.dart';
import 'package:intochat_os_flutter_shell/host/windowing/host_window_manager.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/chat_workspace_client.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/chat_workspace_controller.dart';
import 'package:intochat_os_flutter_shell/workspace/shell_activation_router.dart';

import 'host_shell_fakes.dart';

void _testDefaultsToHostOs() {
  IntoChatOSHostEnv.setCliArguments(const []);
  expect(
    IntoChatOSHostEnv.resolveShellMode(
      isWebOverride: false,
      fromDefine: '',
      processEnvironment: const {},
    ),
    ShellMode.hostOs,
  );
}

void _expectSovereign({
  bool isWeb = false,
  Map<String, String> env = const {},
}) => expect(
  IntoChatOSHostEnv.resolveShellMode(
    isWebOverride: isWeb,
    fromDefine: '',
    processEnvironment: env,
  ),
  ShellMode.sovereignBareMetal,
);

void _testResolvesSovereignBareMetal() {
  _expectSovereign(isWeb: true);
  _expectSovereign(env: const {'INTOCHAT_SOVEREIGN_DRM': '1'});
  _expectSovereign(env: const {'INTOCHATOS_SHELL': 'sovereign'});
  IntoChatOSHostEnv.setCliArguments(const ['--shell-mode=sovereign']);
  _expectSovereign();
  IntoChatOSHostEnv.setCliArguments(const []);
}

Future<void> _testNativeAndSplitWindowLifecycle() async {
  final backend = FakeHostWindowBackend();
  final manager = HostWindowManager(backend: backend, brainId: 'local');
  await manager.openOrFocusApp(appId: 'figcraft');
  expect(backend.opened.single.appId, 'figcraft');
  expect(backend.opened.single.title, 'FigCraft');

  await manager.openOrFocusApp(
    appId: 'screen.dynamic/calc',
    preferSplitPane: true,
  );
  expect(manager.hasSplitPane, isTrue);
  expect(manager.splitPaneWindow?.appId, 'screen.dynamic/calc');
  expect(backend.opened.length, 1);

  await manager.popOutSplitPane();
  expect(manager.hasSplitPane, isFalse);
  expect(backend.opened.length, 2);
  expect(backend.opened.last.appId, 'screen.dynamic/calc');
}

DesktopWindowProjection _proj(String id, String app, String title) =>
    DesktopWindowProjection(
      id: id,
      appId: app,
      title: title,
      viewportUri: 'local/apps/$app',
      activeTabId: id,
    );

Future<void> _testSyncSkipsOldStartupWindows() async {
  final backend = FakeHostWindowBackend();
  final manager = HostWindowManager(backend: backend, brainId: 'local');
  expect(manager.restorePreviousWindowsOnStartup, isFalse);
  final initial = [
    _proj('w-chat', 'ino', 'Ino'),
    _proj('w-old-files', 'files', 'Files'),
  ];
  await manager.syncFromProjection(DesktopShellProjection(windows: initial));
  expect(backend.opened, isEmpty);

  await manager.syncFromProjection(
    DesktopShellProjection(
      windows: [...initial, _proj('w-fig', 'figcraft', 'FigCraft')],
    ),
  );
  expect(backend.opened.length, 1);
  expect(backend.opened.single.appId, 'figcraft');
}

Future<void> _testSyncRestoresPreviousWindows() async {
  final backend = FakeHostWindowBackend();
  final manager = HostWindowManager(
    backend: backend,
    brainId: 'local',
    restorePreviousWindowsOnStartup: true,
  );
  await manager.syncFromProjection(
    DesktopShellProjection(
      windows: [
        _proj('w-chat', 'ino', 'Ino'),
        _proj('w-fig', 'figcraft', 'FigCraft'),
      ],
    ),
  );
  expect(backend.opened.length, 1);
  expect(backend.opened.single.appId, 'figcraft');
}

Future<void> _testGridcraftSplitAndWebBridge() async {
  final manager = HostWindowManager(
    backend: FakeHostWindowBackend(),
    brainId: 'local',
  );
  expect(HostWindowManager.isLightweightSplitApp('gridcraft'), isTrue);
  expect(HostWindowManager.plainHumanTitleFor('marketplace'), 'Marketplace');
  expect(
    HostWindowManager.plainHumanTitleFor('creator'),
    'Skill & Pack Builder',
  );

  var primaryFocused = 0;
  final chatRes = await manager.openWindowOpenUri(
    'os://window/open?app=ino&doc=ignored',
    preferSplitPane: true,
    onFocusPrimaryChat: () => primaryFocused++,
  );
  expect(chatRes, isNull);
  expect(primaryFocused, 1);
  await _verifyWebBridgePendingDoc(manager);
}

Future<void> _verifyWebBridgePendingDoc(HostWindowManager manager) async {
  final gridSpec = await manager.openWindowOpenUri(
    'os://window/open?app=gridcraft&doc=budget.csv',
    preferSplitPane: true,
  );
  expect(gridSpec?.appId, 'gridcraft');
  expect(gridSpec?.activeDocument, 'budget.csv');
  expect(manager.isWebBridgeReady(gridSpec!.windowId), isFalse);
  expect(manager.pendingDocumentFor(gridSpec.windowId), 'budget.csv');
  manager.markWebBridgeReady(gridSpec.windowId);
  expect(manager.isWebBridgeReady(gridSpec.windowId), isTrue);
  expect(manager.consumePendingDocument(gridSpec.windowId), 'budget.csv');
  expect(manager.pendingDocumentFor(gridSpec.windowId), isNull);
}

Future<void> _testShellDirectMountAndShortcuts(WidgetTester tester) async {
  final backend = FakeHostWindowBackend();
  final session = BrainSessionController(brainId: 'local');
  var paletteToggles = 0;
  var newSessions = 0;
  final chatCtrl = ChatWorkspaceController(
    client: FakeHostChatClient(const ChatShelfDto()),
  );
  await _pumpHostShell(
    tester,
    backend,
    session,
    chatCtrl,
    onTogglePalette: () => paletteToggles++,
    onNewChatSession: () => newSessions++,
  );
  await _verifyShellStructureAndShortcuts(
    tester,
    backend,
    () => newSessions,
    () => paletteToggles,
  );
  chatCtrl.dispose();
  session.dispose();
}

Future<void> _pumpHostShell(
  WidgetTester tester,
  FakeHostWindowBackend backend,
  BrainSessionController session,
  ChatWorkspaceController chatCtrl, {
  required VoidCallback onTogglePalette,
  required VoidCallback onNewChatSession,
}) async {
  final router = ShellActivationRouter(
    readState: () =>
        const ShellRoutingState(currentBrain: 'local', isDesktopRoot: true),
    sendAct: (_, _) async => null,
  );
  await tester.pumpWidget(
    wrapWarmPaperScaffold(
      BrainSessionScope(
        controller: session,
        child: HostChatFirstShell(
          activationRouter: router,
          onTogglePalette: onTogglePalette,
          windowManager: HostWindowManager(backend: backend),
          chatController: chatCtrl,
          onNewChatSession: onNewChatSession,
        ),
      ),
    ),
  );
  await tester.pump();
}

Future<void> _verifyShellStructureAndShortcuts(
  WidgetTester tester,
  FakeHostWindowBackend backend,
  int Function() readNewSessions,
  int Function() readPaletteToggles,
) async {
  expect(find.byKey(const ValueKey('host-chat-first-shell')), findsOneWidget);
  expect(find.byKey(const ValueKey('host-primary-chat')), findsOneWidget);
  expect(find.byKey(const ValueKey('space-rail')), findsNothing);
  expect(find.byKey(const ValueKey('space-channel-sidebar')), findsNothing);
  expect(find.byKey(const ValueKey('sidebar-footer-account')), findsOneWidget);
  expect(find.byType(AccountProfileButton), findsOneWidget);

  await sendControlCombo(tester, LogicalKeyboardKey.keyN);
  expect(readNewSessions(), 1);
  await sendControlCombo(tester, LogicalKeyboardKey.keyK);
  expect(readPaletteToggles(), 1);
  await sendControlCombo(tester, LogicalKeyboardKey.comma);
  expect(backend.opened.any((w) => w.appId == 'settings'), isTrue);
  await sendControlCombo(tester, LogicalKeyboardKey.keyN, shift: true);
  expect(backend.opened.any((w) => w.appId == 'chat'), isTrue);
}

void main() {
  test('defaults to hostOs on desktop', _testDefaultsToHostOs);
  test('resolves sovereignBareMetal', _testResolvesSovereignBareMetal);
  test(
    'spawns native figcraft and splits dynamic',
    _testNativeAndSplitWindowLifecycle,
  );
  test('syncFromProjection skips old windows', _testSyncSkipsOldStartupWindows);
  test('syncFromProjection restores windows', _testSyncRestoresPreviousWindows);
  test(
    'supports gridcraft split and webBridge',
    _testGridcraftSplitAndWebBridge,
  );
  testWidgets('mounts chat and shortcuts', _testShellDirectMountAndShortcuts);
}
