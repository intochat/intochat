import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/workspace/files/files_browser_client.dart';
import 'package:intochat_os_flutter_shell/workspace/files/files_workspace_controller.dart';
import 'package:intochat_os_flutter_shell/workspace/files/files_workspace_window.dart';

import 'files_workspace_controller_test.dart';

Widget _wrap(Widget child, {double width = 1100, double height = 720}) {
  return MaterialApp(
    theme: UiTheme.light(null),
    home: Scaffold(
      body: SizedBox(width: width, height: height, child: child),
    ),
  );
}

void main() {
  testWidgets(
    'renders toolbar, sidebar, list/grid toggle, quickview, and status bar',
    (tester) async {
      final client = FakeFilesBrowserClient();
      client.operations = const [
        OperationStatusDto(
          id: 'op-1',
          label: 'Copying archive.zip',
          fraction: 0.45,
          status: '45%',
        ),
      ];
      final ctrl = FilesWorkspaceController(client: client);
      addTearDown(() {
        ctrl.dispose();
        client.changesController.close();
      });
      await ctrl.initialize();

      await tester.pumpWidget(_wrap(FilesWorkspaceWindow(controller: ctrl)));
      await tester.pumpAndSettle();

      expect(find.byKey(const ValueKey('files-toolbar')), findsOneWidget);
      expect(find.byKey(const ValueKey('files-sidebar')), findsOneWidget);
      expect(find.byKey(const ValueKey('files-list-view')), findsOneWidget);
      expect(find.byKey(const ValueKey('files-status-bar')), findsOneWidget);
      expect(find.byKey(const ValueKey('files-ops-pill')), findsOneWidget);
      expect(find.text('Documents'), findsWidgets);
      expect(find.text('README.md'), findsOneWidget);

      // Toggle to Grid view
      await tester.tap(find.byKey(const ValueKey('files-view-toggle')));
      await tester.pumpAndSettle();
      expect(find.byKey(const ValueKey('files-grid-view')), findsOneWidget);

      // Toggle back to List view
      await tester.tap(find.byKey(const ValueKey('files-view-toggle')));
      await tester.pumpAndSettle();
      expect(find.byKey(const ValueKey('files-list-view')), findsOneWidget);

      // Select README.md and open QuickView via Space key
      await tester.tap(find.byKey(const ValueKey('files-row:readme')));
      await tester.pump(const Duration(milliseconds: 350));
      await tester.pumpAndSettle();
      expect(find.text('3 items · 1 selected'), findsOneWidget);

      await tester.sendKeyEvent(LogicalKeyboardKey.space);
      await tester.pumpAndSettle();
      expect(find.byKey(const ValueKey('files-quick-view')), findsOneWidget);
      expect(find.text('# Hello IntoChat'), findsOneWidget);

      // Close QuickView via Escape
      await tester.sendKeyEvent(LogicalKeyboardKey.escape);
      await tester.pumpAndSettle();
      expect(find.byKey(const ValueKey('files-quick-view')), findsNothing);
    },
  );

  testWidgets('disables New menu and guards create at synthetic storage root', (
    tester,
  ) async {
    final client = FakeFilesBrowserClient();
    final ctrl = FilesWorkspaceController(client: client);
    addTearDown(() {
      ctrl.dispose();
      client.changesController.close();
    });
    await ctrl.initialize();

    expect(ctrl.activeFolderId, isNull);
    expect(ctrl.canCreateInCurrentFolder, isFalse);

    await tester.pumpWidget(_wrap(FilesWorkspaceWindow(controller: ctrl)));
    await tester.pumpAndSettle();

    // Tapping disabled New button does not open the menu.
    await tester.tap(find.byKey(const ValueKey('files-new-menu')));
    await tester.pumpAndSettle();
    expect(find.byKey(const ValueKey('files-menu-new-folder')), findsNothing);

    // Direct controller calls at synthetic storage root do not send empty parentFolderId.
    await ctrl.createFolder('BlockedFolder');
    await ctrl.createTextFile('blocked.txt', 'hello');
    expect(client.calls.where((c) => c.startsWith('CreateFolder:')), isEmpty);
    expect(client.calls.where((c) => c.startsWith('WriteText:')), isEmpty);
  });

  testWidgets('opens New Folder modal dialog and creates folder', (
    tester,
  ) async {
    final client = FakeFilesBrowserClient();
    final ctrl = FilesWorkspaceController(client: client);
    addTearDown(() {
      ctrl.dispose();
      client.changesController.close();
    });
    await ctrl.initialize();
    await ctrl.browse('local', folderId: 'f-docs');

    await tester.pumpWidget(_wrap(FilesWorkspaceWindow(controller: ctrl)));
    await tester.pumpAndSettle();

    await tester.tap(find.byKey(const ValueKey('files-new-menu')));
    await tester.pumpAndSettle();
    await tester.tap(find.byKey(const ValueKey('files-menu-new-folder')));
    await tester.pumpAndSettle();

    await tester.enterText(
      find.byKey(const ValueKey('files-dialog-folder-name')),
      'Reports',
    );
    await tester.tap(find.byKey(const ValueKey('files-dialog-folder-create')));
    await tester.pumpAndSettle();

    expect(client.calls, contains('CreateFolder:local:Reports'));
  });

  testWidgets(
    'renders single empty state and handles narrow viewport without overflow',
    (tester) async {
      final client = FakeFilesBrowserClient();
      client.pages['local::root'] = const DirectoryPageDto(
        connection: 'local',
        items: [],
      );
      final ctrl = FilesWorkspaceController(client: client);
      addTearDown(() {
        ctrl.dispose();
        client.changesController.close();
      });
      await ctrl.initialize();

      await tester.pumpWidget(
        _wrap(FilesWorkspaceWindow(controller: ctrl), width: 640, height: 500),
      );
      await tester.pumpAndSettle();

      expect(find.byKey(const ValueKey('files-empty-state')), findsOneWidget);
      expect(find.text('This folder is empty'), findsOneWidget);
      expect(tester.takeException(), isNull);
    },
  );
}
