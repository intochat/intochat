import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/runtime/host/ic_view_host.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

Map<String, dynamic> _cmd(String signal) => {
  'signal': signal,
  'payload': <String, dynamic>{},
};

Map<String, dynamic> _allV8ControlsTree() => {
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
    {
      'kind': 'button',
      'key': 'btn1',
      'label': 'Save',
      'variant': 'Primary',
      'size': 'Sm',
      'command': _cmd('ui.control.clicked'),
    },
    {
      'kind': 'iconButton',
      'key': 'ib1',
      'icon': 'gear',
      'tooltip': 'Settings',
      'variant': 'Soft',
      'size': 'Lg',
      'command': _cmd('ui.control.clicked'),
    },
    {
      'kind': 'hyperlinkPill',
      'key': 'hp1',
      'label': 'Docs',
      'inlineLink': true,
      'command': _cmd('ui.control.clicked'),
    },
    {
      'kind': 'keyCap',
      'label': 'Ctrl+/',
      'keys': ['Ctrl', '/'],
    },
  ],
};

Widget _wrap(IcThemeData theme, Widget child) => Directionality(
  textDirection: TextDirection.ltr,
  child: IcTheme(
    data: theme,
    child: MediaQuery(
      data: const MediaQueryData(size: Size(960, 1400)),
      child: Overlay(
        initialEntries: [
          OverlayEntry(
            builder: (_) => SingleChildScrollView(
              child: Padding(padding: const EdgeInsets.all(16), child: child),
            ),
          ),
        ],
      ),
    ),
  ),
);

void main() {
  for (final entry in [
    ('warmPaper', IcThemeData.warmPaper()),
    ('obsidianInk', IcThemeData.obsidianInk()),
  ]) {
    testWidgets(
      'renders all 19 V8 controls + upgraded controls in ${entry.$1}',
      (tester) async {
        final dispatched = <UiCommand>[];
        final root = UiNode.parse(_allV8ControlsTree());

        await tester.pumpWidget(
          _wrap(entry.$2, IcViewHost(node: root, onDispatch: dispatched.add)),
        );
        await tester.pumpAndSettle();

        expect(tester.takeException(), isNull);
        expect(find.text('Bold'), findsOneWidget);
        expect(find.text('Deploy'), findsOneWidget);
        expect(find.text('Export'), findsOneWidget);
        expect(find.text('Drop files here'), findsOneWidget);
        expect(find.text('Ctrl'), findsOneWidget);
        expect(find.text('/'), findsOneWidget);

        await tester.tap(find.text('Bold'));
        await tester.pump();
        expect(dispatched.any((c) => c.signal == 'ui.control.toggled'), isTrue);

        await tester.tap(find.text('Week'));
        await tester.pump();
        expect(
          dispatched.any((c) => c.signal == 'ui.control.selected'),
          isTrue,
        );

        await tester.ensureVisible(find.text('Save'));
        await tester.pumpAndSettle();
        await tester.tap(find.text('Save'));
        await tester.pump();
        expect(dispatched.any((c) => c.signal == 'ui.control.clicked'), isTrue);
      },
    );
  }
}
