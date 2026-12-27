import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

final class _V5ScreenRepo implements ScreenRepository {
  _V5ScreenRepo(this.rootJson);
  final Map<String, dynamic> rootJson;
  final List<UiCommand> dispatched = [];

  @override
  Future<PublishedScreenView> readScreen(String appId) async =>
      PublishedScreenView.fromPublishedJson({
        'generation': 1,
        'view': {'title': 'UI v5 Showcase', 'root': rootJson},
      });

  @override
  Future<PublishedScreenView> readChildScreen(
    String parentAppId,
    String childPath,
  ) => readScreen(parentAppId);

  @override
  Future<void> dispatch(String appId, UiCommand command) async {
    dispatched.add(command);
  }
}

Map<String, dynamic> _all25V5NodesRoot() => {
  'kind': 'navigationView',
  'key': 'nav:settings',
  'sidebarWidth': 248,
  'searchKey': 'tb:nav-search',
  'searchPlaceholder': 'Search settings…',
  'onSearch': {'target': '.', 'signal': 'nav.search'},
  'onSelect': {'target': '.', 'signal': 'nav.select'},
  'items': [
    {'id': 'general', 'label': 'General', 'icon': 'settings', 'selected': true},
    {'id': 'vault', 'label': 'Vault', 'icon': 'shield-check'},
    {
      'id': 'danger',
      'label': 'Danger',
      'icon': 'triangle-alert',
      'danger': true,
      'dividerBefore': true,
    },
  ],
  'content': {
    'kind': 'dockPanel',
    'key': 'dock:main',
    'top': {
      'kind': 'commandBar',
      'key': 'cmd:bar',
      'primary': [
        {
          'kind': 'brandIcon',
          'key': 'bi:openai',
          'assetId': 'openai',
          'size': 20,
        },
        {'kind': 'keyCap', 'label': 'Ctrl + /'},
      ],
      'secondary': [
        {
          'kind': 'hyperlinkPill',
          'key': 'hp:book1',
          'label': 'Book1.xlsx',
          'appIcon': 'file-spreadsheet',
          'command': {'target': '.', 'signal': 'open.book1'},
        },
      ],
    },
    'bottom': {
      'kind': 'statusBar',
      'key': 'sb:main',
      'leading': [
        {'kind': 'text', 'value': 'Ready'},
      ],
      'trailing': [
        {'kind': 'text', 'value': 'UI v5'},
      ],
    },
    'center': {
      'kind': 'scrollViewer',
      'key': 'sv:body',
      'padding': 16,
      'child': {
        'kind': 'column',
        'gap': 12,
        'children': [
          {
            'kind': 'breadcrumbBar',
            'key': 'bc:path',
            'segments': [
              {'id': 'root', 'label': 'Workspace', 'icon': 'folder'},
              {'id': 'q4', 'label': 'Q4'},
            ],
            'onSelect': {'target': '.', 'signal': 'bc.select'},
          },
          {
            'kind': 'expander',
            'key': 'exp:1',
            'title': 'Advanced',
            'expanded': true,
            'content': {'kind': 'text', 'value': 'Expanded details'},
          },
          {
            'kind': 'popover',
            'key': 'pop:1',
            'open': true,
            'anchor': {'kind': 'text', 'value': 'Model Router'},
            'content': {'kind': 'text', 'value': 'IntoChat Auto'},
          },
          {
            'kind': 'modalOverlay',
            'key': 'modal:1',
            'title': 'Vault Prompt',
            'secureCaptureGuard': true,
            'content': {'kind': 'text', 'value': 'Protected secret form'},
          },
          {
            'kind': 'drawer',
            'key': 'drawer:1',
            'title': 'Task Inspector',
            'content': {'kind': 'text', 'value': 'Task metadata'},
          },
          {
            'kind': 'taskProgressCard',
            'key': 'tpc:1',
            'title': 'Analyzing Book1.xlsx',
            'steps': [
              {'label': 'Lease file', 'status': 'done'},
              {'label': 'Write formula', 'status': 'working'},
            ],
          },
          {
            'kind': 'chartCard',
            'key': 'cc:1',
            'title': 'Revenue',
            'chartKind': 'bar',
            'series': [
              {'label': 'Q3', 'value': 42.5},
              {'label': 'Q4', 'value': 58.0, 'target': 55.0},
            ],
          },
          {
            'kind': 'markdrawCard',
            'key': 'md:1',
            'diagramId': 'arch-v5',
            'revision': 3,
            'svgMarkup': '<svg viewBox="0 0 10 10"></svg>',
          },
          {
            'kind': 'voiceClipCard',
            'key': 'vc:1',
            'clipId': 'clip-1',
            'durationLabel': '0:24',
            'transcriptExcerpt': 'Schedule 14:00 sync',
          },
          {
            'kind': 'coloredTabStrip',
            'key': 'cts:1',
            'tabs': [
              {
                'id': 'work',
                'label': 'Work',
                'colorHex': '#1F5EFF',
                'selected': true,
              },
            ],
            'onSelect': {'target': '.', 'signal': 'tab.select'},
          },
          {
            'kind': 'mediaGrid',
            'key': 'mg:1',
            'columns': 2,
            'items': [
              {'id': 'img1', 'title': 'Diagram.png', 'thumbnailUri': ''},
            ],
          },
          {
            'kind': 'callDock',
            'key': 'cd:1',
            'actions': [
              {
                'key': 'btn:mute',
                'icon': 'mic-off',
                'tooltip': 'Mute',
                'label': 'Mute',
                'command': {'target': '.', 'signal': 'call.mute'},
              },
            ],
          },
          {
            'kind': 'graphCanvas',
            'key': 'gc:1',
            'queryText': 'MATCH (a)-[r]->(b) RETURN a,b',
            'nodes': [
              {
                'id': 'n1',
                'label': 'IntoChat',
                'tone': 'accent',
                'x': 0,
                'y': 0,
              },
            ],
            'edges': [
              {'fromId': 'n1', 'toId': 'n1', 'label': 'OWNS'},
            ],
          },
          {
            'kind': 'filterChipBar',
            'key': 'fcb:1',
            'chips': [
              {
                'id': 'xlsx',
                'label': 'Spreadsheets',
                'selected': true,
                'count': 4,
              },
            ],
            'onToggle': {'target': '.', 'signal': 'filter.toggle'},
          },
          {
            'kind': 'treeView',
            'key': 'tv:1',
            'selectedId': 'drive',
            'items': [
              {'id': 'drive', 'label': 'Google Drive', 'icon': 'cloud'},
            ],
            'onSelect': {'target': '.', 'signal': 'tree.select'},
          },
          {
            'kind': 'propertyGrid',
            'key': 'pg:1',
            'title': 'Metadata',
            'entries': [
              {'label': 'Source', 'value': 'Local Workspace', 'copyable': true},
            ],
          },
          {
            'kind': 'metricCard',
            'key': 'mc:1',
            'label': 'Throughput',
            'value': '142 tok/s',
            'delta': '+12%',
            'deltaTone': 'done',
            'icon': 'cpu',
          },
        ],
      },
    },
  },
};

void main() {
  testWidgets(
    'NeuronWindowScreen renders all 25 UI v5 nodes at 1240x810 and 680x500 with zero overflow and zero duplicate desktop titlebar',
    (tester) async {
      final repo = _V5ScreenRepo(_all25V5NodesRoot());
      for (final size in [const Size(1240, 810), const Size(680, 500)]) {
        await tester.binding.setSurfaceSize(size);
        await tester.pumpWidget(
          IcRootApp(
            themeOverride: IcThemeData.warmPaper(),
            home: NeuronWindowScreen(appId: 'settings', repository: repo),
          ),
        );
        await tester.pumpAndSettle();

        expect(find.text('General'), findsOneWidget);
        expect(find.text('Vault'), findsOneWidget);
        expect(find.text('Book1.xlsx'), findsOneWidget);
        expect(find.text('142 tok/s'), findsOneWidget);
        // Zero duplicate inner desktop titlebar ('Refresh' icon button only appears in web header).
        expect(find.byTooltip('Refresh'), findsNothing);
        expect(tester.takeException(), isNull);
      }

      await tester.tap(find.text('Vault'));
      await tester.pumpAndSettle();
      expect(repo.dispatched.any((c) => c.signal == 'nav.select'), isTrue);
      addTearDown(() => tester.binding.setSurfaceSize(null));
    },
  );
}
