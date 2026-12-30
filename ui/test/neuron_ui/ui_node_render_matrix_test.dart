import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';

import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/runtime/host/ic_view_host.dart';
import 'package:intochat_os_flutter_shell/runtime/host/screen_view_model.dart';
import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';
import 'package:intochat_os_flutter_shell/shell/neuron_window_screen.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

import '../helpers/fake_screen_repository.dart';

final class _MatrixCase {
  const _MatrixCase({
    required this.name,
    required this.rootJson,
    required this.verify,
    this.compactSize = const Size(760, 560),
    this.settle = true,
  });

  final String name;
  final Map<String, Object?> rootJson;
  final void Function() verify;
  final Size compactSize;
  final bool settle;
}

Map<String, Object?> _cmd(String signal) => {
  'target': '.',
  'signal': signal,
  'args': <String, Object?>{},
};

Future<void> _pumpBoundedMatrixNode(
  WidgetTester tester, {
  required Map<String, Object?> rootJson,
  required IcThemeData theme,
  required Size viewport,
  bool settle = true,
}) async {
  final errors = <FlutterErrorDetails>[];
  final previousOnError = FlutterError.onError;
  FlutterError.onError = errors.add;
  try {
    tester.view.physicalSize = viewport;
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.reset);

    final node = UiNode.parse(rootJson);
    await tester.pumpWidget(
      IcRootApp(
        themeOverride: theme,
        home: SizedBox(
          width: viewport.width,
          height: viewport.height,
          child: IcViewHost(node: node, onDispatch: (_) {}),
        ),
      ),
    );
    if (settle) {
      await tester.pumpAndSettle();
    } else {
      await tester.pump();
    }
  } finally {
    FlutterError.onError = previousOnError;
  }

  expect(
    tester.takeException(),
    isNull,
    reason: 'Unexpected exception at $viewport (${theme.brightness})',
  );
  expect(
    errors,
    isEmpty,
    reason:
        'Unexpected FlutterError(s) at $viewport (${theme.brightness}): '
        '${errors.map((e) => e.exceptionAsString()).join('; ')}',
  );
}

final List<_MatrixCase> _matrixCases = <_MatrixCase>[
  _MatrixCase(
    name: 'core layout & display nodes (splitPane, panel, column, row, grid, heading, text, markdown, codeBlock, divider, badge, statusPill, listItem, banner, emptyState)',
    rootJson: {
      'kind': 'splitPane',
      'ratio': 0.3,
      'leadingExtent': 240,
      'leading': {
        'kind': 'column',
        'gap': 8,
        'children': [
          {'kind': 'heading', 'value': 'Core Display', 'level': 2},
          {'kind': 'text', 'value': 'GROUP', 'role': 'group'},
          {
            'kind': 'listItem',
            'key': 'li:docs',
            'title': 'IntoChat OS Docs',
            'icon': 'globe',
            'selected': true,
          },
          {'kind': 'divider', 'label': 'Status'},
          {
            'kind': 'row',
            'gap': 8,
            'children': [
              {'kind': 'badge', 'label': 'Local', 'tone': 'done'},
              {'kind': 'statusPill', 'statusKind': 'done', 'label': 'Healthy'},
            ],
          },
        ],
      },
      'trailing': {
        'kind': 'column',
        'gap': 10,
        'children': [
          {
            'kind': 'banner',
            'key': 'banner:guard',
            'title': 'Isolated Session',
            'message': 'Bounded viewport check active.',
            'tone': 'success',
          },
          {
            'kind': 'grid',
            'columns': 2,
            'gap': 10,
            'children': [
              {
                'kind': 'panel',
                'key': 'panel:md',
                'title': 'Markdown',
                'children': [
                  {
                    'kind': 'markdown',
                    'value': '**Smart routing** is `enabled`',
                  },
                ],
              },
              {
                'kind': 'panel',
                'key': 'panel:code',
                'title': 'Config',
                'children': [
                  {
                    'kind': 'codeBlock',
                    'code': 'profile = "balanced"',
                    'language': 'toml',
                  },
                ],
              },
            ],
          },
          {
            'kind': 'emptyState',
            'title': 'No warnings',
            'icon': 'sparkles',
            'suggestions': [
              {'kind': 'button', 'key': 'btn:sug', 'label': 'Try this'},
            ],
          },
        ],
      },
    },
    verify: () {
      expect(find.text('Core Display'), findsOneWidget);
      expect(find.text('IntoChat OS Docs'), findsOneWidget);
      expect(find.text('Isolated Session'), findsOneWidget);
      expect(find.text('No warnings'), findsOneWidget);
      expect(find.text('Try this'), findsOneWidget);
    },
  ),
  _MatrixCase(
    name: 'core input & data nodes (button, iconButton, toggle, checkBox, textBox, select, slider, tabs, dataTable, approvalCard, settingRow)',
    rootJson: {
      'kind': 'scrollViewer',
      'key': 'sv:core-inputs',
      'padding': 12,
      'child': {
        'kind': 'column',
        'gap': 10,
        'children': [
          {
            'kind': 'row',
            'gap': 8,
            'children': [
              {
                'kind': 'button',
                'key': 'btn:save',
                'label': 'Save',
                'variant': 'Primary',
                'size': 'Sm',
                'command': _cmd('core.save'),
              },
              {
                'kind': 'iconButton',
                'key': 'ibtn:refresh',
                'icon': 'refresh-cw',
                'tooltip': 'Refresh',
                'variant': 'Soft',
                'size': 'Lg',
                'command': _cmd('core.refresh'),
              },
              {
                'kind': 'tabs',
                'key': 'tabs:mode',
                'selectedId': 'a',
                'items': [
                  {'id': 'a', 'label': 'Tab A'},
                  {'id': 'b', 'label': 'Tab B'},
                ],
                'onSelect': _cmd('core.tab'),
              },
            ],
          },
          {
            'kind': 'grid',
            'columns': 2,
            'gap': 10,
            'children': [
              {
                'kind': 'toggle',
                'key': 'toggle:auto',
                'label': 'Auto route',
                'isOn': true,
                'onToggle': _cmd('core.toggle'),
              },
              {
                'kind': 'checkBox',
                'key': 'chk:local',
                'label': 'Prefer local',
                'isOn': false,
                'onToggle': _cmd('core.check'),
              },
            ],
          },
          {
            'kind': 'textBox',
            'key': 'tb:key',
            'label': 'API Key',
            'kindName': 'secret',
            'value': '',
            'onSubmit': _cmd('core.secret'),
          },
          {
            'kind': 'select',
            'key': 'sel:profile',
            'label': 'Priority',
            'selectedId': 'balanced',
            'options': [
              {'id': 'balanced', 'label': 'Balanced'},
              {'id': 'local-first', 'label': 'Local First'},
            ],
            'onSelect': _cmd('core.select'),
          },
          {
            'kind': 'slider',
            'key': 'sld:temp',
            'label': 'Temperature',
            'value': 0.5,
            'min': 0,
            'max': 1,
            'step': 0.1,
            'onChange': _cmd('core.slider'),
          },
          {
            'kind': 'settingRow',
            'key': 'row:secret',
            'title': 'Vault Secret',
            'description': 'Encrypted in PIN-Vault',
            'control': {
              'kind': 'button',
              'key': 'btn:add-secret',
              'label': '+ Add Secret',
            },
          },
          {
            'kind': 'dataTable',
            'key': 'table:providers',
            'title': 'Providers',
            'columns': ['Name', 'State'],
            'rows': [
              ['Ollama', 'Ready'],
            ],
          },
          {
            'kind': 'approvalCard',
            'key': 'appr:1',
            'id': '1',
            'title': 'Save key',
            'summary': 'Store credential',
            'status': 'pending',
            'approveLabel': 'Allow once',
            'rejectLabel': 'Deny',
            'onApprove': _cmd('core.approve'),
            'onReject': _cmd('core.reject'),
            'rows': [
              {'label': 'Scope', 'oldValue': 'None', 'newValue': 'Vault'},
            ],
          },
        ],
      },
    },
    verify: () {
      expect(find.text('Save'), findsOneWidget);
      expect(find.text('Auto route'), findsOneWidget);
      expect(find.text('Ollama'), findsOneWidget);
      expect(find.text('Allow once'), findsOneWidget);
    },
  ),
  _MatrixCase(
    name: 'v5 shell chrome & navigation nodes (navigationView, dockPanel, commandBar, statusBar, scrollViewer, breadcrumbBar, brandIcon, keyCap, hyperlinkPill, treeView, filterChipBar, coloredTabStrip)',
    compactSize: const Size(680, 500),
    rootJson: {
      'kind': 'navigationView',
      'key': 'nav:v5',
      'sidebarWidth': 220,
      'searchKey': 'tb:nav-search',
      'searchPlaceholder': 'Search…',
      'onSearch': _cmd('nav.search'),
      'onSelect': _cmd('nav.select'),
      'items': [
        {
          'id': 'general',
          'label': 'General',
          'icon': 'settings',
          'selected': true,
        },
        {'id': 'vault', 'label': 'Vault', 'icon': 'shield-check'},
        {
          'id': 'danger',
          'label': 'Danger Zone',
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
            {
              'kind': 'keyCap',
              'label': 'Ctrl+/',
              'keys': ['Ctrl', '/'],
            },
          ],
          'secondary': [
            {
              'kind': 'hyperlinkPill',
              'key': 'hp:book1',
              'label': 'Book1.xlsx',
              'appIcon': 'file-spreadsheet',
              'command': _cmd('open.book1'),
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
          'key': 'sv:v5-nav',
          'padding': 12,
          'child': {
            'kind': 'column',
            'gap': 10,
            'children': [
              {
                'kind': 'breadcrumbBar',
                'key': 'bc:path',
                'segments': [
                  {'id': 'root', 'label': 'Workspace', 'icon': 'folder'},
                  {'id': 'q4', 'label': 'Q4'},
                ],
                'onSelect': _cmd('bc.select'),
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
                  {
                    'id': 'specs',
                    'label': 'Specs',
                    'colorHex': '#16A34A',
                    'selected': false,
                  },
                ],
                'onSelect': _cmd('tab.select'),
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
                'onToggle': _cmd('filter.toggle'),
              },
              {
                'kind': 'treeView',
                'key': 'tv:1',
                'selectedId': 'drive',
                'items': [
                  {
                    'id': 'drive',
                    'label': 'Google Drive',
                    'icon': 'cloud',
                    'expanded': true,
                    'children': [
                      {
                        'id': 'sheet1',
                        'label': 'Q4 Budget',
                        'icon': 'file-text',
                      },
                    ],
                  },
                ],
                'onSelect': _cmd('tree.select'),
              },
            ],
          },
        },
      },
    },
    verify: () {
      expect(find.text('General'), findsOneWidget);
      expect(find.text('Danger Zone'), findsOneWidget);
      expect(find.text('Book1.xlsx'), findsOneWidget);
      expect(find.text('Google Drive'), findsOneWidget);
    },
  ),
  _MatrixCase(
    name: 'v5 cards, visualizations & viewport nodes (expander, popover, taskProgressCard, chartCard, markdrawCard, voiceClipCard, mediaGrid, callDock, graphCanvas, propertyGrid, metricCard, viewport)',
    compactSize: const Size(680, 500),
    rootJson: {
      'kind': 'scrollViewer',
      'key': 'sv:v5-cards',
      'padding': 12,
      'child': {
        'kind': 'column',
        'gap': 12,
        'children': [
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
            'revision': 42,
            'svgMarkup': '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 200 80"><rect x="10" y="10" width="80" height="40" fill="#0f172a"/></svg>',
          },
          {
            'kind': 'voiceClipCard',
            'key': 'vc:1',
            'clipId': 'clip-1',
            'durationLabel': '0:24',
            'transcriptExcerpt': 'Schedule 14:00 sync',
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
                'command': _cmd('call.mute'),
              },
              {
                'key': 'btn:end',
                'icon': 'phone-off',
                'tooltip': 'End Call',
                'label': 'End Call',
                'tone': 'danger',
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
                'x': 80,
                'y': 60,
              },
            ],
            'edges': [
              {'fromId': 'n1', 'toId': 'n1', 'label': 'OWNS'},
            ],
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
          {
            'kind': 'viewport',
            'key': 'vp:docs',
            'studioId': 'IntoChat OS Docs',
            'embedUrl': 'https://intochat.ai/docs/v1.6',
          },
        ],
      },
    },
    verify: () {
      expect(find.text('Expanded details'), findsOneWidget);
      expect(find.text('arch-v5'), findsOneWidget);
      expect(find.text('Rev #42'), findsOneWidget);
      expect(find.text('142 tok/s'), findsOneWidget);
    },
  ),
  _MatrixCase(
    name: 'v5 overlays (modalOverlay with secureCaptureGuard and drawer) on bounded viewports',
    rootJson: {
      'kind': 'column',
      'gap': 12,
      'children': [
        {'kind': 'heading', 'value': 'Overlay Host', 'level': 2},
        {
          'kind': 'modalOverlay',
          'key': 'modal:vault',
          'title': 'Add Secret to PIN-Vault',
          'width': 520,
          'secureCaptureGuard': true,
          'content': {'kind': 'text', 'value': 'Protected secret form'},
        },
        {
          'kind': 'drawer',
          'key': 'drawer:detail',
          'title': 'Task Inspector',
          'width': 320,
          'content': {'kind': 'text', 'value': 'Task metadata'},
        },
      ],
    },
    verify: () {
      expect(find.text('Capture Guard'), findsOneWidget);
      expect(find.text('Protected secret form'), findsOneWidget);
      expect(find.text('Task Inspector'), findsOneWidget);
    },
  ),
  _MatrixCase(
    name: 'v8 actions & text inputs (toggleButton, splitButton, dropDownButton, buttonGroup, menuFlyout, searchBox, passwordBox, pinInput, textArea, numberBox, tagInput)',
    rootJson: {
      'kind': 'scrollViewer',
      'key': 'sv:v8-inputs',
      'padding': 16,
      'child': {
        'kind': 'column',
        'gap': 8,
        'children': [
          {
            'kind': 'toggleButton',
            'key': 'tb1',
            'label': 'Bold',
            'isPressed': true,
            'onToggle': _cmd('ui.control.toggled'),
          },
          {
            'kind': 'splitButton',
            'key': 'sb1',
            'label': 'Deploy',
            'variant': 'Primary',
            'items': [
              {'id': 'staging', 'label': 'Staging', 'shortcut': 'Ctrl+S'},
              {
                'id': 'prod',
                'label': 'Production',
                'danger': true,
                'dividerBefore': true,
              },
            ],
            'command': _cmd('ui.control.clicked'),
            'onSelectItem': _cmd('ui.control.selected'),
          },
          {
            'kind': 'dropDownButton',
            'key': 'dd1',
            'label': 'Export',
            'items': [
              {'id': 'pdf', 'label': 'PDF'},
              {'id': 'csv', 'label': 'CSV'},
            ],
            'onSelectItem': _cmd('ui.control.selected'),
          },
          {
            'kind': 'buttonGroup',
            'key': 'bg1',
            'selectedId': 'day',
            'items': [
              {'id': 'day', 'label': 'Day'},
              {'id': 'week', 'label': 'Week'},
            ],
            'onSelect': _cmd('ui.control.selected'),
          },
          {
            'kind': 'menuFlyout',
            'key': 'mf1',
            'open': true,
            'items': [
              {'id': 'copy', 'label': 'Copy', 'shortcut': 'Ctrl+C'},
              {'id': 'delete', 'label': 'Delete', 'danger': true},
            ],
            'onSelect': _cmd('ui.control.selected'),
          },
          {
            'kind': 'searchBox',
            'key': 'srch1',
            'placeholder': 'Search workspace…',
            'shortcutHint': 'Ctrl+K',
            'onSubmit': _cmd('ui.control.submitted'),
          },
          {
            'kind': 'passwordBox',
            'key': 'pw1',
            'label': 'API Key',
            'sealed': true,
            'revealable': true,
            'onSubmit': _cmd('ui.control.submitted'),
          },
          {
            'kind': 'pinInput',
            'key': 'pin1',
            'length': 6,
            'value': '123',
            'onSubmit': _cmd('ui.control.submitted'),
          },
          {
            'kind': 'textArea',
            'key': 'ta1',
            'label': 'Notes',
            'maxLength': 200,
            'maxLines': 4,
            'onSubmit': _cmd('ui.control.submitted'),
          },
          {
            'kind': 'numberBox',
            'key': 'nb1',
            'label': 'Retries',
            'value': 3,
            'min': 0,
            'max': 10,
            'unit': 'x',
            'onChange': _cmd('ui.control.changed'),
          },
          {
            'kind': 'tagInput',
            'key': 'ti1',
            'label': 'Tags',
            'tags': ['v8', 'sdui'],
            'onChange': _cmd('ui.control.changed'),
          },
        ],
      },
    },
    verify: () {
      expect(find.text('Bold'), findsOneWidget);
      expect(find.text('Deploy'), findsOneWidget);
      expect(find.text('Export'), findsOneWidget);
      expect(find.text('Week'), findsOneWidget);
    },
  ),
  _MatrixCase(
    name: 'v8 pickers, selectors & composer (fileDropZone, radioGroup, segmentedControl, rangeSlider, datePicker, timePicker, colorPicker, chatComposer)',
    rootJson: {
      'kind': 'scrollViewer',
      'key': 'sv:v8-pickers',
      'padding': 16,
      'child': {
        'kind': 'column',
        'gap': 8,
        'children': [
          {
            'kind': 'fileDropZone',
            'key': 'fd1',
            'prompt': 'Drop files here',
            'acceptHint': '.png, .jpg',
            'onSelect': _cmd('ui.control.selected'),
          },
          {
            'kind': 'radioGroup',
            'key': 'rg1',
            'label': 'Mode',
            'selectedId': 'fast',
            'horizontal': true,
            'options': [
              {'id': 'fast', 'label': 'Fast'},
              {'id': 'deep', 'label': 'Deep'},
            ],
            'onSelect': _cmd('ui.control.selected'),
          },
          {
            'kind': 'segmentedControl',
            'key': 'sc1',
            'selectedId': 'grid',
            'options': [
              {'id': 'list', 'label': 'List'},
              {'id': 'grid', 'label': 'Grid'},
            ],
            'onSelect': _cmd('ui.control.selected'),
          },
          {
            'kind': 'rangeSlider',
            'key': 'rs1',
            'label': 'Budget',
            'start': 20,
            'end': 80,
            'min': 0,
            'max': 100,
            'prefix': r'$',
            'onChange': _cmd('ui.control.changed'),
          },
          {
            'kind': 'datePicker',
            'key': 'dp1',
            'label': 'Due Date',
            'valueIso': '2026-12-27',
            'onSelect': _cmd('ui.control.selected'),
          },
          {
            'kind': 'timePicker',
            'key': 'tp1',
            'label': 'Reminder',
            'value': '09:00',
            'onSelect': _cmd('ui.control.selected'),
          },
          {
            'kind': 'colorPicker',
            'key': 'cp1',
            'label': 'Accent',
            'valueHex': '#C85A32',
            'onSelect': _cmd('ui.control.selected'),
          },
          {
            'kind': 'chatComposer',
            'key': 'cc1',
            'placeholder': 'Ask IntoChat…',
            'mode': 'idle',
            'modelLabel': 'Neon',
            'attachments': ['spec.md'],
            'onSubmit': _cmd('ui.control.submitted'),
            'onAttach': _cmd('ui.control.clicked'),
          },
        ],
      },
    },
    verify: () {
      expect(find.text('Drop files here'), findsOneWidget);
      expect(find.text('Fast'), findsOneWidget);
      expect(find.text('Grid'), findsOneWidget);
      expect(find.byType(IcChatComposer), findsOneWidget);
    },
  ),
  _MatrixCase(
    name: 'triad feedback & multimodal nodes (progressBar, progressRing, toast, settingSection, contentDialog, infoBadge, brandAvatar, hydrationBanner, menuAnchor, imageGalleryCard, videoCard, embeddedAppCard)',
    settle: false,
    rootJson: {
      'kind': 'scrollViewer',
      'key': 'sv:triad',
      'padding': 16,
      'child': {
        'kind': 'column',
        'gap': 12,
        'children': [
          {
            'kind': 'progressBar',
            'key': 'pb:sync',
            'value': 0.65,
            'label': '65%',
            'animate': false,
          },
          {
            'kind': 'progressRing',
            'key': 'pr:sync',
            'value': 0.5,
            'animate': false,
          },
          {
            'kind': 'toast',
            'key': 'toast:saved',
            'message': 'Saved',
            'actionLabel': 'Undo',
            'onAction': _cmd('toast.undo'),
          },
          {
            'kind': 'settingSection',
            'key': 'sec:gen',
            'eyebrow': 'General',
            'children': [
              {
                'kind': 'settingRow',
                'key': 'row:1',
                'title': 'Startup',
                'control': {
                  'kind': 'toggle',
                  'key': 't:1',
                  'label': 'On',
                  'isOn': true,
                },
              },
            ],
          },
          {
            'kind': 'contentDialog',
            'key': 'dlg:confirm',
            'title': 'Confirm action',
            'body': 'Proceed?',
            'actions': [
              {'kind': 'button', 'key': 'btn:ok', 'label': 'OK'},
            ],
          },
          {'kind': 'infoBadge', 'count': 4},
          {'kind': 'brandAvatar', 'monogram': 'IC|', 'size': 28},
          {
            'kind': 'hydrationBanner',
            'key': 'hb:1',
            'modelName': 'LFM3-1.7B',
            'progress': 0.42,
            'speedLabel': '18 MB/s',
          },
          {
            'kind': 'menuAnchor',
            'key': 'ma:1',
            'trigger': {'kind': 'button', 'key': 'btn:m', 'label': 'Menu'},
            'items': [
              {'id': 'a', 'label': 'Alpha'},
            ],
          },
          {
            'kind': 'imageGalleryCard',
            'key': 'img:1',
            'title': 'Shots',
            'images': [
              {'uri': 'local://shot.png', 'caption': 'Shot 1'},
            ],
          },
          {
            'kind': 'videoCard',
            'key': 'vid:1',
            'src': 'local://clip.mp4',
            'title': 'Demo Clip',
            'durationLabel': '0:42',
          },
          {
            'kind': 'embeddedAppCard',
            'key': 'app:1',
            'appId': 'gridcraft',
            'title': 'Q4 Budget',
            'appKind': 'artcraft',
            'interactiveByDefault': true,
          },
        ],
      },
    },
    verify: () {
      expect(find.byKey(const ValueKey('pb:sync')), findsOneWidget);
      expect(find.byType(IcProgressRing), findsOneWidget);
      expect(find.byType(IcToast), findsOneWidget);
      expect(find.byType(IcSettingSection), findsOneWidget);
      expect(find.byType(IcContentDialog), findsOneWidget);
      expect(find.byType(IcInfoBadge), findsOneWidget);
      expect(find.byType(IcBrandAvatar), findsOneWidget);
      expect(find.byType(IcHydrationBanner), findsOneWidget);
      expect(find.byType(IcMenuAnchor), findsOneWidget);
      expect(find.byType(IcImageGalleryCard), findsOneWidget);
      expect(find.byType(IcVideoCard), findsOneWidget);
      expect(find.byType(IcInlineAppCard), findsOneWidget);
    },
  ),
];

void main() {
  final themes = <(String, IcThemeData)>[
    ('warmPaper', IcThemeData.warmPaper()),
    ('obsidianInk', IcThemeData.obsidianInk()),
  ];

  group('UiNode bounded-viewport rendering & overflow matrix', () {
    for (final matrixCase in _matrixCases) {
      for (final (themeName, theme) in themes) {
        final viewports = <Size>[const Size(1280, 820), matrixCase.compactSize];
        for (final viewport in viewports) {
          testWidgets(
            '${matrixCase.name} renders cleanly in $themeName at ${viewport.width.toInt()}x${viewport.height.toInt()}',
            (tester) async {
              await _pumpBoundedMatrixNode(
                tester,
                rootJson: matrixCase.rootJson,
                theme: theme,
                viewport: viewport,
                settle: matrixCase.settle,
              );
              matrixCase.verify();
            },
          );
        }
      }
    }

    for (final (themeName, theme) in themes) {
      testWidgets(
        'NeuronWindowScreen with splitPane + child neuronRef renders cleanly in $themeName at 1280x820 and 680x500 with zero duplicate desktop titlebar',
        (tester) async {
          final errors = <FlutterErrorDetails>[];
          final previousOnError = FlutterError.onError;
          FlutterError.onError = errors.add;
          addTearDown(() => FlutterError.onError = previousOnError);

          final repo = FakeScreenRepository(
            view: PublishedScreenView.fromPublishedJson({
              'generation': 1,
              'view': {
                'title': 'Settings',
                'root': {
                  'kind': 'splitPane',
                  'leading': {
                    'kind': 'panel',
                    'key': 'panel:nav',
                    'children': [
                      {
                        'kind': 'button',
                        'key': 'btn:nav-ai',
                        'label': 'AI & Routing',
                      },
                    ],
                  },
                  'trailing': {
                    'kind': 'neuronRef',
                    'refKind': 'child',
                    'neuronUri': 'ai',
                  },
                },
              },
            }),
            childViews: {
              'ai': PublishedScreenView.fromPublishedJson({
                'generation': 2,
                'view': {
                  'title': 'AI & Routing',
                  'root': {
                    'kind': 'column',
                    'children': [
                      {'kind': 'heading', 'value': 'Child Pane', 'level': 2},
                      {'kind': 'text', 'value': 'Child loaded cleanly'},
                    ],
                  },
                },
              }),
            },
          );
          addTearDown(repo.close);

          for (final viewport in const [Size(1280, 820), Size(680, 500)]) {
            errors.clear();
            FlutterError.onError = errors.add;
            try {
              tester.view.physicalSize = viewport;
              tester.view.devicePixelRatio = 1.0;
              addTearDown(tester.view.reset);

              await tester.pumpWidget(
                IcRootApp(
                  themeOverride: theme,
                  home: NeuronWindowScreen(appId: 'settings', repository: repo),
                ),
              );
              await tester.pumpAndSettle();
            } finally {
              FlutterError.onError = previousOnError;
            }

            expect(find.text('AI & Routing'), findsOneWidget);
            expect(find.text('Child Pane'), findsOneWidget);
            expect(find.text('Child loaded cleanly'), findsOneWidget);
            expect(find.bySemanticsLabel('Refresh'), findsNothing);
            expect(tester.takeException(), isNull);
            expect(errors, isEmpty);
          }
        },
      );
    }
  });
}
