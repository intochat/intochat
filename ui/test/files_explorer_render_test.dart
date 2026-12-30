import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';

import 'package:intochat_os_flutter_shell/controls/display/ic_file_entry_row.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_file_grid_card.dart';
import 'package:intochat_os_flutter_shell/runtime/host/ic_view_host.dart';
import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

void main() {
  testWidgets(
    'Files Explorer DockPanel + BreadcrumbBar + IcFileEntryRow renders crisp 44px single-line rows',
    (tester) async {
      tester.view.physicalSize = const Size(1280, 800);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);

      final node = UiNode.parse({
        'kind': 'dockPanel',
        'key': 'dock:files-explorer',
        'top': {
          'kind': 'breadcrumbBar',
          'key': 'breadcrumbs:files',
          'segments': [
            {'id': 'mount:local', 'label': 'This PC', 'icon': 'hard-drive'},
            {'id': 'path:design', 'label': 'design', 'icon': 'folder'},
          ],
        },
        'center': {
          'kind': 'column',
          'gap': 6,
          'padding': 12,
          'children': [
            {
              'kind': 'fileEntryRow',
              'key': 'row:folder:assets',
              'name': 'assets',
              'isFolder': true,
              'sourceBadge': 'Local · design',
              'onSelect': {'target': '.', 'signal': 'files.browse'},
            },
            {
              'kind': 'fileEntryRow',
              'key': 'row:file:intochat',
              'name': 'IntoChat.figcraft',
              'isFolder': false,
              'iconAsset': 'assets/brands/artcraft/figcraft.png',
              'sourceBadge': 'Local · design',
              'sizeLabel': '10.4 MB',
              'actionLabel': 'FigCraft',
              'selected': true,
              'onSelect': {'target': '.', 'signal': 'files.select-file'},
            },
          ],
        },
        'bottom': {
          'kind': 'statusBar',
          'key': 'status:files',
          'framed': true,
          'leading': [
            {'kind': 'text', 'value': '1 folders · 1 files'},
          ],
          'trailing': [
            {'kind': 'badge', 'label': 'HardDenyList Active', 'tone': 'done'},
          ],
        },
      });

      await tester.pumpWidget(
        IcRootApp(
          themeController: IcThemeController(),
          home: SizedBox.expand(
            child: IcViewHost(node: node, onDispatch: (_) {}),
          ),
        ),
      );
      await tester.pump();

      expect(tester.takeException(), isNull);
      expect(find.byType(IcFileEntryRow), findsNWidgets(2));
      final rowRect = tester.getRect(find.byType(IcFileEntryRow).last);
      expect(rowRect.height, lessThanOrEqualTo(48.0));
    },
  );

  testWidgets(
    'IcFileGridCard renders folder and file cards with zero overflow',
    (tester) async {
      tester.view.physicalSize = const Size(920, 620);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.resetPhysicalSize);

      final node = UiNode.parse({
        'kind': 'grid',
        'columns': 2,
        'gap': 12,
        'children': [
          {
            'kind': 'fileGridCard',
            'key': 'grid-card:design',
            'name': 'design',
            'isFolder': true,
            'sourceBadge': 'Local · This PC',
            'metaLabel': 'Folder',
          },
          {
            'kind': 'fileGridCard',
            'key': 'grid-card:intochat',
            'name': 'IntoChat.figcraft',
            'isFolder': false,
            'iconAsset': 'assets/brands/artcraft/figcraft.png',
            'sourceBadge': 'Local · design',
            'metaLabel': '10.4 MB',
            'selected': true,
          },
        ],
      });

      await tester.pumpWidget(
        IcRootApp(
          themeController: IcThemeController(),
          home: SizedBox.expand(
            child: Padding(
              padding: const EdgeInsets.all(16),
              child: IcViewHost(node: node, onDispatch: (_) {}),
            ),
          ),
        ),
      );
      await tester.pump();

      expect(tester.takeException(), isNull);
      expect(find.byType(IcFileGridCard), findsNWidgets(2));
    },
  );
}
