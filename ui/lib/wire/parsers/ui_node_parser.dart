import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_approval_card.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_select.dart';
import 'package:intochat_os_flutter_shell/controls/navigation/ic_tabs.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_text_box.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';
import 'package:intochat_os_flutter_shell/wire/parsers/layout_node_parser.dart';
import 'package:intochat_os_flutter_shell/wire/parsers/control_node_parser.dart';
import 'package:intochat_os_flutter_shell/wire/parsers/shell_node_parser.dart';
import 'package:intochat_os_flutter_shell/wire/parsers/feedback_node_parser.dart';

abstract final class UiNodeParser {
  static UiNode parse(Map<String, dynamic> json) {
    final kind = (json['kind'] ?? '').toString();
    return switch (kind) {
      'panel' => PanelUiNode(
        key: _str(json['key']),
        title: _strOrNull(json['title']),
        subtitle: _strOrNull(json['subtitle']),
        surface: _str(json['surfaceKind'], 'elevated'),
        padding: _num(json['padding'], 16),
        children: _nodes(json['children']),
      ),
      'splitPane' => SplitPaneUiNode(
        leading: json['leading'] is Map
            ? parse(Map<String, dynamic>.from(json['leading'] as Map))
            : const EmptyStateUiNode(title: ''),
        trailing: json['trailing'] is Map
            ? parse(Map<String, dynamic>.from(json['trailing'] as Map))
            : const EmptyStateUiNode(title: ''),
        ratio: _num(json['ratio'], 0.25),
        leadingExtent: _num(json['leadingExtent'], 260),
        gap: _num(json['gap'], 16),
        shellFrame: json['shellFrame'] == true,
      ),
      'grid' => GridUiNode(
        columns: _int(json['columns'], 2),
        gap: _num(json['gap'], 12),
        children: _nodes(json['children']),
      ),
      'column' => ColumnUiNode(
        gap: _num(json['gap'], 12),
        padding: _num(json['padding'], 0),
        extents: _doubles(json['extents']),
        align: _strOrNull(json['align']),
        maxWidth: json['maxWidth'] is num
            ? (json['maxWidth'] as num).toDouble()
            : null,
        children: _nodes(json['children']),
      ),
      'row' => RowUiNode(
        gap: _num(json['gap'], 12),
        padding: _num(json['padding'], 0),
        extents: _doubles(json['extents']),
        justify: _strOrNull(json['justify']),
        children: _nodes(json['children']),
      ),
      'divider' => DividerUiNode(label: _strOrNull(json['label'])),
      'textBox' => TextBoxUiNode(
        key: _str(json['key']),
        label: _str(json['label']),
        kind: _parseTextBoxKind(json['textBoxKind']),
        value: _strOrNull(json['value']),
        placeholder: _strOrNull(json['placeholder']),
        helper: _strOrNull(json['helper']),
        error: _strOrNull(json['error']),
        liveChange: json['liveChange'] == true,
        enabled: json['enabled'] != false,
        visible: json['visible'] != false,
        tooltip: _strOrNull(json['tooltip']),
        onSubmit: UiCommand.fromJson(json['onSubmit']),
        onChange: UiCommand.fromJson(json['onChange']),
        maxLength: json['maxLength'] is num
            ? (json['maxLength'] as num).toInt()
            : null,
        shortcutHint: _strOrNull(json['shortcutHint']),
        sealed: json['sealed'] == true,
        autofocus: json['autoFocus'] == true,
        tabIndex: json['tabIndex'] is num
            ? (json['tabIndex'] as num).toInt()
            : null,
      ),
      'button' => ButtonUiNode(
        key: _str(json['key']),
        label: _str(json['label']),
        icon: _strOrNull(json['icon']),
        tone: _parseButtonTone(
          json['variant'] ?? json['buttonKind'],
          json['tone'],
        ),
        size: UiV8NodeParser.parseControlSize(json['size']),
        enabled: json['enabled'] != false,
        visible: json['visible'] != false,
        tooltip: _strOrNull(json['tooltip']),
        loading: json['loading'] == true,
        expand: json['expand'] == true,
        command: UiCommand.fromJson(json['command']),
        intent: UiIntent.fromJson(json['intent']),
      ),
      'iconButton' => IconButtonUiNode(
        key: _str(json['key']),
        icon: _str(json['icon'], 'circle'),
        tooltip: _str(json['tooltip']),
        tone: (json['variant'] ?? json['buttonKind']) != null
            ? UiV8NodeParser.parseButtonKind(
                json['variant'] ?? json['buttonKind'],
              )
            : IcButtonTone.ghost,
        size: json['size'] != null
            ? UiV8NodeParser.parseControlSize(json['size'])
            : null,
        enabled: json['enabled'] != false,
        visible: json['visible'] != false,
        command: UiCommand.fromJson(json['command']),
        intent: UiIntent.fromJson(json['intent']),
      ),
      'toggle' => ToggleUiNode(
        key: _str(json['key']),
        label: _str(json['label']),
        isOn: json['isOn'] == true,
        help: _strOrNull(json['help']),
        enabled: json['enabled'] != false,
        visible: json['visible'] != false,
        tooltip: _strOrNull(json['tooltip']),
        onToggle: UiCommand.fromJson(json['onToggle']),
      ),
      'checkBox' => CheckBoxUiNode(
        key: _str(json['key']),
        label: _str(json['label']),
        isOn: json['isOn'] == true,
        enabled: json['enabled'] != false,
        visible: json['visible'] != false,
        indeterminate: json['indeterminate'] == true,
        tooltip: _strOrNull(json['tooltip']),
        onToggle: UiCommand.fromJson(json['onToggle']),
      ),
      'select' => SelectUiNode(
        key: _str(json['key']),
        label: _str(json['label']),
        selectedId: _strOrNull(json['selectedId']),
        enabled: json['enabled'] != false,
        visible: json['visible'] != false,
        searchable: json['searchable'] == true,
        showLabel: json['showLabel'] != false,
        tooltip: _strOrNull(json['tooltip']),
        options: [
          for (final o in _list(json['options']))
            if (o is Map)
              IcSelectOption(
                id: _str(o['id']),
                label: _str(o['label']),
                icon: _strOrNull(o['icon']),
                subtitle: _strOrNull(o['subtitle']),
              ),
        ],
        onSelect: UiCommand.fromJson(json['onSelect']),
      ),
      'slider' => SliderUiNode(
        key: _str(json['key']),
        label: _str(json['label']),
        value: _num(json['value'], 0),
        min: _num(json['min'], 0),
        max: _num(json['max'], 100),
        step: _num(json['step'], 1),
        enabled: json['enabled'] != false,
        visible: json['visible'] != false,
        tooltip: _strOrNull(json['tooltip']),
        onChange: UiCommand.fromJson(json['onChange']),
      ),
      'tabs' => TabsUiNode(
        key: _str(json['key']),
        selectedId: _strOrNull(json['selectedId']),
        items: [
          for (final item in _list(json['items']))
            if (item is Map)
              IcTabItem(
                id: _str(item['id']),
                label: _str(item['label']),
                icon: _strOrNull(item['icon']),
                badge: _strOrNull(item['badge']),
              ),
        ],
        onSelect: UiCommand.fromJson(json['onSelect']),
      ),
      'dataTable' => DataTableUiNode(
        key: _str(json['key']),
        title: _str(json['title']),
        columns: [for (final c in _list(json['columns'])) '$c'],
        rows: [
          for (final r in _list(json['rows']))
            if (r is List) [for (final cell in r) '$cell'],
        ],
        select: UiCommand.fromJson(json['select']),
        sortColumn: _strOrNull(json['sortColumn']),
        sortAscending: json['sortAscending'] != false,
        onSortColumn: UiCommand.fromJson(json['onSortColumn']),
      ),
      'badge' => BadgeUiNode(
        label: _str(json['label']),
        tone: _parseStatusTone(json['tone']),
        icon: _strOrNull(json['icon']),
      ),
      'statusPill' => StatusPillUiNode(
        label: _str(json['label']),
        tone: _parseStatusTone(json['statusKind']),
        icon: _strOrNull(json['icon']),
      ),
      'heading' => HeadingUiNode(
        value: _str(json['value']),
        level: _int(json['level'], 2),
        subtitle: _strOrNull(json['subtitle']),
      ),
      'text' => TextUiNode(
        value: _str(json['value']),
        tone: _str(json['tone'], 'neutral'),
        mono: json['mono'] == true,
        tabular: json['tabular'] == true,
        size: json['size'] is num ? (json['size'] as num).toDouble() : null,
        role: _strOrNull(json['role']),
      ),
      'markdown' => MarkdownUiNode(
        value: _str(json['value']),
        editorial: json['editorial'] == true,
      ),
      'codeBlock' => CodeBlockUiNode(
        code: _str(json['code']),
        language: _str(json['language'], 'text'),
        title: _strOrNull(json['title']),
        showLineNumbers: json['showLineNumbers'] != false,
        allowCopy: json['allowCopy'] != false,
        maxHeight: _num(json['maxHeight'], 360),
        isDiff: json['isDiff'] == true,
      ),
      'approvalCard' => ApprovalCardUiNode(
        key: _str(json['key']),
        id: _str(json['id']),
        title: _str(json['title']),
        summary: _str(json['summary']),
        status: _str(json['status'], 'pending'),
        icon: _strOrNull(json['icon']),
        capabilityLabel: _strOrNull(json['capabilityLabel']),
        onApprove: UiCommand.fromJson(json['onApprove']),
        onReject: UiCommand.fromJson(json['onReject']),
        approveLabel: _strOrNull(json['approveLabel']),
        rejectLabel: _strOrNull(json['rejectLabel']),
        rows: [
          for (final r in _list(json['rows']))
            if (r is Map)
              IcApprovalRow(
                label: _str(r['label']),
                oldValue: _str(r['oldValue']),
                newValue: _str(r['newValue']),
                amount: _strOrNull(r['amount']),
                warn: r['warn'] == true,
              ),
        ],
      ),
      'emptyState' => EmptyStateUiNode(
        title: _str(json['title']),
        body: _strOrNull(json['body']),
        icon: _strOrNull(json['icon']),
        lottieSource: _strOrNull(json['lottieSource']),
        framed: json['framed'] != false,
        suggestions: _nodes(json['suggestions']),
      ),
      'neuronRef' => NeuronRefUiNode(
        refKind: _str(json['refKind'], 'child'),
        neuronUri: _str(json['neuronUri']),
      ),
      'masterDetail' => MasterDetailUiNode(
        key: _str(json['key']),
        master: _nodes(json['master']),
        detail: _nodes(json['detail']),
        masterWidth: _num(json['masterWidth'], 340),
        searchKey: _strOrNull(json['searchKey']),
        searchValue: _strOrNull(json['searchValue']),
        searchPlaceholder: _strOrNull(json['searchPlaceholder']),
        onSearch: UiCommand.fromJson(json['onSearch']),
      ),
      'listItem' => ListItemUiNode(
        key: _str(json['key']),
        title: _str(json['title']),
        subtitle: _strOrNull(json['subtitle']),
        icon: _strOrNull(json['icon']),
        brandAsset: _strOrNull(json['brandAsset']),
        trailingBadge: _strOrNull(json['trailingBadge']),
        trailingTone: _parseStatusTone(json['trailingTone']),
        selected: json['selected'] == true,
        onSelect: UiCommand.fromJson(json['onSelect']),
        intent: UiIntent.fromJson(json['intent']),
        compact: json['compact'] == true,
        caretIndicator: json['caretIndicator'] == true,
        onTrailingAction: UiCommand.fromJson(json['onTrailingAction']),
        trailingActionIcon: _strOrNull(json['trailingActionIcon']),
        trailingActionTooltip: _strOrNull(json['trailingActionTooltip']),
      ),
      'settingRow' => SettingRowUiNode(
        key: _str(json['key']),
        title: _str(json['title']),
        description: _strOrNull(json['description']),
        icon: _strOrNull(json['icon']),
        showDivider: json['showDivider'] != false,
        control: json['control'] is Map
            ? parse(Map<String, dynamic>.from(json['control'] as Map))
            : const EmptyStateUiNode(title: ''),
      ),
      'inlineSave' => InlineSaveUiNode(
        key: _str(json['key']),
        label: _str(json['label']),
        value: _str(json['value']),
        placeholder: _strOrNull(json['placeholder']),
        enabled: json['enabled'] != false,
        visible: json['visible'] != false,
        onSave: UiCommand.fromJson(json['onSave']),
      ),
      'banner' => BannerUiNode(
        key: _str(json['key']),
        message: _str(json['message']),
        tone: _parseStatusTone(json['tone']),
        title: _strOrNull(json['title']),
        icon: _strOrNull(json['icon']),
        action: json['action'] is Map
            ? parse(Map<String, dynamic>.from(json['action'] as Map))
            : null,
        secondaryAction: json['secondaryAction'] is Map
            ? parse(Map<String, dynamic>.from(json['secondaryAction'] as Map))
            : null,
        onDismiss: UiCommand.fromJson(json['onDismiss']),
      ),
      'lottie' => LottieUiNode(
        key: _str(json['key']),
        source: _str(json['source']),
        stateMarker: _strOrNull(json['stateMarker']),
        loopMarker: _strOrNull(json['loopMarker']),
        adaptThemeColors: json['adaptThemeColors'] == true,
        colorPalette: json['colorPalette'] is Map
            ? {
                for (final e in (json['colorPalette'] as Map).entries)
                  '${e.key}': '${e.value}',
              }
            : null,
        width: _num(json['width'], 48),
        height: _num(json['height'], 48),
        loop: json['loop'] != false,
        autoplay: json['autoplay'] != false,
        speed: _num(json['speed'], 1.0),
        fallbackIcon: _strOrNull(json['fallbackIcon']),
        semanticsLabel: _strOrNull(json['semanticsLabel']),
      ),
      'viewport' => ViewportUiNode(
        key: _str(json['key']),
        studioId: _str(json['studioId']),
        embedUrl: _str(json['embedUrl']),
        documentPath: _strOrNull(json['documentPath']),
        allowPopOut: json['allowPopOut'] != false,
      ),
      _ =>
        UiShellNodeParser.tryParse(kind, json) ??
            UiFeedbackNodeParser.tryParse(kind, json) ??
            UiV5NodeParser.tryParse(kind, json) ??
            UiV8NodeParser.tryParse(kind, json) ??
            TextUiNode(value: _str(json['value'], kind)),
    };
  }
}

List<Object?> _list(Object? v) => v is List ? v : const [];
List<UiNode> _nodes(Object? v) => [
  for (final item in _list(v))
    if (item is Map) UiNodeParser.parse(Map<String, dynamic>.from(item)),
];
String _str(Object? v, [String fallback = '']) => v?.toString() ?? fallback;
String? _strOrNull(Object? v) => v?.toString();
List<double>? _doubles(Object? raw) => raw is List
    ? [
        for (final item in raw)
          if (item is num) item.toDouble(),
      ]
    : null;
double _num(Object? v, double fallback) => v is num ? v.toDouble() : fallback;
int _int(Object? v, int fallback) => v is num ? v.toInt() : fallback;

IcTextBoxKind _parseTextBoxKind(Object? raw) => switch ('$raw'.toLowerCase()) {
  'search' => IcTextBoxKind.search,
  'number' => IcTextBoxKind.number,
  'secret' => IcTextBoxKind.secret,
  'multiline' => IcTextBoxKind.multiline,
  _ => IcTextBoxKind.text,
};

IcButtonTone _parseButtonTone(Object? variant, Object? tone) =>
    switch ('$variant'.toLowerCase()) {
      'primary' => IcButtonTone.primary,
      'soft' => IcButtonTone.soft,
      'ghost' => IcButtonTone.ghost,
      'dangersecondary' || 'danger' || 'destructive' => IcButtonTone.danger,
      'dangerprimary' => IcButtonTone.dangerPrimary,
      'link' => IcButtonTone.link,
      _ when '$tone'.toLowerCase() == 'accent' => IcButtonTone.primary,
      _ => IcButtonTone.secondary,
    };

IcStatusTone _parseStatusTone(Object? raw) => switch ('$raw'.toLowerCase()) {
  'done' || 'ok' || 'success' => IcStatusTone.done,
  'working' || 'thinking' || 'pending' => IcStatusTone.thinking,
  'error' || 'fault' || 'danger' => IcStatusTone.fault,
  'accent' || 'info' => IcStatusTone.accent,
  _ => IcStatusTone.neutral,
};
