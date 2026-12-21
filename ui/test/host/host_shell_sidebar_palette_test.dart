import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/desktop/launcher/command_palette.dart';
import 'package:intochat_os_flutter_shell/host/companion/host_tray_and_orb_controller.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/src/widgets/ino/living_mascot.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/chat_sidebar.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/chat_workspace_client.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/chat_workspace_controller.dart';

import 'host_shell_fakes.dart';

const List<SmartAppTileSpec> _paletteSampleApps = [
  SmartAppTileSpec(
    id: 'marketplace',
    name: 'Marketplace',
    category: 'Store',
    neuronUri: 'neuron://local/apps/marketplace',
    icon: LucideIcons.store,
    color: Color(0xFF0066CC),
  ),
  SmartAppTileSpec(
    id: 'vault',
    name: 'Vault',
    category: 'Security',
    neuronUri: 'neuron://local/apps/vault',
    icon: LucideIcons.lock,
    color: Color(0xFF0066CC),
  ),
  SmartAppTileSpec(
    id: 'creator',
    name: 'Creator',
    category: 'Studio',
    neuronUri: 'neuron://local/apps/creator',
    icon: LucideIcons.sparkles,
    color: Color(0xFF0066CC),
  ),
];

ChatShelfThreadDto _thread(String id, String title, int hour, int minute) =>
    ChatShelfThreadDto(
      threadId: id,
      title: title,
      kind: ChatThreadKind.ino,
      updatedAt: DateTime.utc(2026, 12, 18, hour, minute),
    );

Future<void> _pumpSidebar(
  WidgetTester tester,
  ChatWorkspaceController ctrl,
) async {
  await tester.pumpWidget(
    wrapWarmPaperScaffold(
      ChatSidebar(
        controller: ctrl,
        onHideSidebar: () {},
        onAddFriend: () {},
        onCreateRoom: () {},
      ),
    ),
  );
  await tester.pump();
}

Future<void> _testSidebarNewestToOldestSorting(WidgetTester tester) async {
  final ctrl = ChatWorkspaceController(
    client: FakeHostChatClient(
      ChatShelfDto(
        threads: [
          _thread('t-old', 'Older Session', 10, 0),
          _thread('t-new', 'Newest Session', 16, 30),
        ],
      ),
    ),
  );
  await ctrl.initialize();
  await _pumpSidebar(tester, ctrl);
  final newBtn = tester.getTopLeft(
    find.byKey(const ValueKey('sidebar-new-session-btn')),
  );
  expect(
    newBtn.dy,
    lessThan(tester.getTopLeft(find.text('Newest Session')).dy),
  );
  expect(
    tester.getTopLeft(find.text('Newest Session')).dy,
    lessThan(tester.getTopLeft(find.text('Older Session')).dy),
  );
  ctrl.dispose();
}

Future<void> _testCommandPalettePlainNames(WidgetTester tester) async {
  await tester.pumpWidget(
    wrapWarmPaperScaffold(
      CommandPalette(onClose: () {}, apps: _paletteSampleApps),
    ),
  );
  await tester.pump();
  expect(find.textContaining('neuron://'), findsNothing);
  expect(find.text('Marketplace'), findsOneWidget);
  expect(find.text('Secret Vault'), findsOneWidget);
  expect(find.text('Skill & Pack Builder'), findsOneWidget);
}

Future<void> _testCompanionOrbSizeAndTap(WidgetTester tester) async {
  var tapped = false;
  await tester.pumpWidget(
    InoCompanionOrbApp(state: InoPersonaState.idle, onTap: () => tapped = true),
  );
  await tester.pump();
  final orb = find.byKey(const ValueKey('ino-companion-orb-button'));
  expect(orb, findsOneWidget);
  expect(tester.getSize(orb), const Size(88, 88));
  await tester.tap(orb);
  expect(tapped, isTrue);
}

void main() {
  testWidgets(
    'ChatSidebar orders today sessions newest-to-oldest under New Session',
    _testSidebarNewestToOldestSorting,
  );
  testWidgets(
    'CommandPalette hides neuron:// URIs and pins plain tool names',
    _testCommandPalettePlainNames,
  );
  testWidgets(
    'InoCompanionOrbApp renders 88x88 circular orb',
    _testCompanionOrbSizeAndTap,
  );
}
