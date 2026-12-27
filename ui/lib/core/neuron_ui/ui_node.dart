import 'package:flutter/foundation.dart';

import '../design/ic_palette.dart';
import '../kit/ic_content.dart';
import '../kit/ic_select.dart';
import '../kit/ic_tabs.dart';
import '../kit/ic_text_box.dart';

@immutable
final class UiCommand {
  const UiCommand({required this.target, required this.signal, this.args, this.value});

  final String target;
  final String signal;
  final Object? args;
  final String? value;

  UiCommand withValue(String nextValue) =>
      UiCommand(target: target, signal: signal, args: args, value: nextValue);

  UiCommand prefixed(String childKey) {
    final nextTarget = (target.isEmpty || target == '.') ? childKey : '$childKey/$target';
    return UiCommand(target: nextTarget, signal: signal, args: args, value: value);
  }

  static UiCommand? fromJson(Object? raw) {
    if (raw is! Map) return null;
    final signal = raw['signal']?.toString() ?? '';
    if (signal.isEmpty) return null;
    return UiCommand(
      target: raw['target']?.toString() ?? '.',
      signal: signal,
      args: raw['args'],
    );
  }
}

@immutable
final class UiIntent {
  const UiIntent({required this.kind, this.arg});
  final String kind;
  final String? arg;

  static UiIntent? fromJson(Object? raw) {
    if (raw is! Map) return null;
    final kind = (raw['intentKind'] ?? raw['kind'])?.toString() ?? '';
    if (kind.isEmpty) return null;
    return UiIntent(kind: kind, arg: raw['arg']?.toString());
  }
}

sealed class UiNode {
  const UiNode();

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
            ? UiNode.parse(Map<String, dynamic>.from(json['leading'] as Map))
            : const EmptyStateUiNode(title: ''),
        trailing: json['trailing'] is Map
            ? UiNode.parse(Map<String, dynamic>.from(json['trailing'] as Map))
            : const EmptyStateUiNode(title: ''),
        ratio: _num(json['ratio'], 0.25),
        leadingExtent: _num(json['leadingExtent'], 260),
        gap: _num(json['gap'], 16),
      ),
      'grid' => GridUiNode(
        columns: _int(json['columns'], 2),
        gap: _num(json['gap'], 12),
        children: _nodes(json['children']),
      ),
      'column' => ColumnUiNode(
        gap: _num(json['gap'], 12),
        padding: _num(json['padding'], 0),
        children: _nodes(json['children']),
      ),
      'row' => RowUiNode(
        gap: _num(json['gap'], 12),
        padding: _num(json['padding'], 0),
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
        onSubmit: UiCommand.fromJson(json['onSubmit']),
      ),
      'button' => ButtonUiNode(
        key: _str(json['key']),
        label: _str(json['label']),
        icon: _strOrNull(json['icon']),
        tone: _parseButtonTone(json['variant'], json['tone']),
        enabled: json['enabled'] != false,
        loading: json['loading'] == true,
        command: UiCommand.fromJson(json['command']),
        intent: UiIntent.fromJson(json['intent']),
      ),
      'iconButton' => IconButtonUiNode(
        key: _str(json['key']),
        icon: _str(json['icon'], 'circle'),
        tooltip: _str(json['tooltip']),
        enabled: json['enabled'] != false,
        command: UiCommand.fromJson(json['command']),
        intent: UiIntent.fromJson(json['intent']),
      ),
      'toggle' => ToggleUiNode(
        key: _str(json['key']),
        label: _str(json['label']),
        isOn: json['isOn'] == true,
        help: _strOrNull(json['help']),
        enabled: json['enabled'] != false,
        onToggle: UiCommand.fromJson(json['onToggle']),
      ),
      'checkBox' => CheckBoxUiNode(
        key: _str(json['key']),
        label: _str(json['label']),
        isOn: json['isOn'] == true,
        enabled: json['enabled'] != false,
        onToggle: UiCommand.fromJson(json['onToggle']),
      ),
      'select' => SelectUiNode(
        key: _str(json['key']),
        label: _str(json['label']),
        selectedId: _strOrNull(json['selectedId']),
        enabled: json['enabled'] != false,
        options: [
          for (final o in _list(json['options']))
            if (o is Map)
              IcSelectOption(id: _str(o['id']), label: _str(o['label'])),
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
              ),
        ],
        onSelect: UiCommand.fromJson(json['onSelect']),
      ),
      'dataTable' => DataTableUiNode(
        title: _str(json['title']),
        columns: [for (final c in _list(json['columns'])) '$c'],
        rows: [
          for (final r in _list(json['rows']))
            if (r is List) [for (final cell in r) '$cell'],
        ],
        select: UiCommand.fromJson(json['select']),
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
      ),
      'markdown' => MarkdownUiNode(value: _str(json['value'])),
      'codeBlock' => CodeBlockUiNode(
        code: _str(json['code']),
        language: _str(json['language'], 'text'),
        title: _strOrNull(json['title']),
        allowCopy: json['allowCopy'] != false,
        maxHeight: _num(json['maxHeight'], 360),
      ),
      'approvalCard' => ApprovalCardUiNode(
        key: _str(json['key']),
        id: _str(json['id']),
        title: _str(json['title']),
        summary: _str(json['summary']),
        status: _str(json['status'], 'pending'),
        rows: [
          for (final r in _list(json['rows']))
            if (r is Map)
              IcApprovalRow(
                label: _str(r['label']),
                oldValue: _str(r['oldValue']),
                newValue: _str(r['newValue']),
                warn: r['warn'] == true,
              ),
        ],
      ),
      'emptyState' => EmptyStateUiNode(
        title: _str(json['title']),
        body: _strOrNull(json['body']),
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
      ),
      'settingRow' => SettingRowUiNode(
        key: _str(json['key']),
        title: _str(json['title']),
        description: _strOrNull(json['description']),
        icon: _strOrNull(json['icon']),
        control: json['control'] is Map
            ? UiNode.parse(Map<String, dynamic>.from(json['control'] as Map))
            : const EmptyStateUiNode(title: ''),
      ),
      'inlineSave' => InlineSaveUiNode(
        key: _str(json['key']),
        label: _str(json['label']),
        value: _str(json['value']),
        placeholder: _strOrNull(json['placeholder']),
        enabled: json['enabled'] != false,
        onSave: UiCommand.fromJson(json['onSave']),
      ),
      'banner' => BannerUiNode(
        key: _str(json['key']),
        message: _str(json['message']),
        tone: _parseStatusTone(json['tone']),
        title: _strOrNull(json['title']),
        action: json['action'] is Map
            ? UiNode.parse(Map<String, dynamic>.from(json['action'] as Map))
            : null,
      ),
      'lottie' => LottieUiNode(
        key: _str(json['key']),
        source: _str(json['source']),
        stateMarker: _strOrNull(json['stateMarker']),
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
      _ => TextUiNode(value: _str(json['value'], kind)),
    };
  }
}

final class PanelUiNode extends UiNode {
  const PanelUiNode({required this.key, this.title, this.subtitle, required this.surface, required this.padding, required this.children});
  final String key, surface; final String? title, subtitle; final double padding; final List<UiNode> children;
}
final class SplitPaneUiNode extends UiNode {
  const SplitPaneUiNode({required this.leading, required this.trailing, required this.ratio, required this.leadingExtent, required this.gap});
  final UiNode leading, trailing; final double ratio, leadingExtent, gap;
}
final class GridUiNode extends UiNode {
  const GridUiNode({required this.columns, required this.gap, required this.children});
  final int columns; final double gap; final List<UiNode> children;
}
final class ColumnUiNode extends UiNode {
  const ColumnUiNode({required this.gap, required this.padding, required this.children});
  final double gap, padding; final List<UiNode> children;
}
final class RowUiNode extends UiNode {
  const RowUiNode({required this.gap, required this.padding, required this.children});
  final double gap, padding; final List<UiNode> children;
}
final class DividerUiNode extends UiNode {
  const DividerUiNode({this.label}); final String? label;
}
final class TextBoxUiNode extends UiNode {
  const TextBoxUiNode({required this.key, required this.label, required this.kind, this.value, this.placeholder, this.helper, this.error, required this.liveChange, required this.enabled, this.onSubmit});
  final String key, label; final IcTextBoxKind kind; final String? value, placeholder, helper, error; final bool liveChange, enabled; final UiCommand? onSubmit;
}
final class ButtonUiNode extends UiNode {
  const ButtonUiNode({required this.key, required this.label, this.icon, required this.tone, required this.enabled, required this.loading, this.command, this.intent});
  final String key, label; final String? icon; final IcButtonTone tone; final bool enabled, loading; final UiCommand? command; final UiIntent? intent;
}
final class IconButtonUiNode extends UiNode {
  const IconButtonUiNode({required this.key, required this.icon, required this.tooltip, required this.enabled, this.command, this.intent});
  final String key, icon, tooltip; final bool enabled; final UiCommand? command; final UiIntent? intent;
}
final class ToggleUiNode extends UiNode {
  const ToggleUiNode({required this.key, required this.label, required this.isOn, this.help, required this.enabled, this.onToggle});
  final String key, label; final bool isOn, enabled; final String? help; final UiCommand? onToggle;
}
final class CheckBoxUiNode extends UiNode {
  const CheckBoxUiNode({required this.key, required this.label, required this.isOn, required this.enabled, this.onToggle});
  final String key, label; final bool isOn, enabled; final UiCommand? onToggle;
}
final class SelectUiNode extends UiNode {
  const SelectUiNode({required this.key, required this.label, this.selectedId, required this.enabled, required this.options, this.onSelect});
  final String key, label; final String? selectedId; final bool enabled; final List<IcSelectOption> options; final UiCommand? onSelect;
}
final class SliderUiNode extends UiNode {
  const SliderUiNode({required this.key, required this.label, required this.value, required this.min, required this.max, required this.step, required this.enabled, this.onChange});
  final String key, label; final double value, min, max, step; final bool enabled; final UiCommand? onChange;
}
final class TabsUiNode extends UiNode {
  const TabsUiNode({required this.key, this.selectedId, required this.items, this.onSelect});
  final String key; final String? selectedId; final List<IcTabItem> items; final UiCommand? onSelect;
}
final class DataTableUiNode extends UiNode {
  const DataTableUiNode({required this.title, required this.columns, required this.rows, this.select});
  final String title; final List<String> columns; final List<List<String>> rows; final UiCommand? select;
}
final class BadgeUiNode extends UiNode {
  const BadgeUiNode({required this.label, required this.tone, this.icon});
  final String label; final IcStatusTone tone; final String? icon;
}
final class StatusPillUiNode extends UiNode {
  const StatusPillUiNode({required this.label, required this.tone, this.icon});
  final String label; final IcStatusTone tone; final String? icon;
}
final class HeadingUiNode extends UiNode {
  const HeadingUiNode({required this.value, required this.level, this.subtitle});
  final String value; final int level; final String? subtitle;
}
final class TextUiNode extends UiNode {
  const TextUiNode({required this.value, this.tone = 'neutral', this.mono = false});
  final String value, tone; final bool mono;
}
final class MarkdownUiNode extends UiNode {
  const MarkdownUiNode({required this.value}); final String value;
}
final class CodeBlockUiNode extends UiNode {
  const CodeBlockUiNode({required this.code, required this.language, this.title, required this.allowCopy, required this.maxHeight});
  final String code, language; final String? title; final bool allowCopy; final double maxHeight;
}
final class ApprovalCardUiNode extends UiNode {
  const ApprovalCardUiNode({required this.key, required this.id, required this.title, required this.summary, required this.status, required this.rows});
  final String key, id, title, summary, status; final List<IcApprovalRow> rows;
}
final class EmptyStateUiNode extends UiNode {
  const EmptyStateUiNode({required this.title, this.body});
  final String title; final String? body;
}
final class NeuronRefUiNode extends UiNode {
  const NeuronRefUiNode({required this.refKind, required this.neuronUri});
  final String refKind, neuronUri;
}
final class MasterDetailUiNode extends UiNode {
  const MasterDetailUiNode({required this.key, required this.master, required this.detail, required this.masterWidth, this.searchKey, this.searchValue, this.searchPlaceholder, this.onSearch});
  final String key; final List<UiNode> master, detail; final double masterWidth; final String? searchKey, searchValue, searchPlaceholder; final UiCommand? onSearch;
}
final class ListItemUiNode extends UiNode {
  const ListItemUiNode({required this.key, required this.title, this.subtitle, this.icon, this.brandAsset, this.trailingBadge, required this.trailingTone, required this.selected, this.onSelect});
  final String key, title; final String? subtitle, icon, brandAsset, trailingBadge; final IcStatusTone trailingTone; final bool selected; final UiCommand? onSelect;
}
final class SettingRowUiNode extends UiNode {
  const SettingRowUiNode({required this.key, required this.title, this.description, this.icon, required this.control});
  final String key, title; final String? description, icon; final UiNode control;
}
final class InlineSaveUiNode extends UiNode {
  const InlineSaveUiNode({required this.key, required this.label, required this.value, this.placeholder, required this.enabled, this.onSave});
  final String key, label, value; final String? placeholder; final bool enabled; final UiCommand? onSave;
}
final class BannerUiNode extends UiNode {
  const BannerUiNode({required this.key, required this.message, required this.tone, this.title, this.action});
  final String key, message; final IcStatusTone tone; final String? title; final UiNode? action;
}
final class LottieUiNode extends UiNode {
  const LottieUiNode({required this.key, required this.source, this.stateMarker, required this.width, required this.height, required this.loop, required this.autoplay, required this.speed, this.fallbackIcon, this.semanticsLabel});
  final String key, source; final String? stateMarker, fallbackIcon, semanticsLabel; final double width, height, speed; final bool loop, autoplay;
}
final class ViewportUiNode extends UiNode {
  const ViewportUiNode({required this.key, required this.studioId, required this.embedUrl, this.documentPath, required this.allowPopOut});
  final String key, studioId, embedUrl; final String? documentPath; final bool allowPopOut;
}

List<Object?> _list(Object? v) => v is List ? v : const [];
List<UiNode> _nodes(Object? v) => [for (final item in _list(v)) if (item is Map) UiNode.parse(Map<String, dynamic>.from(item))];
String _str(Object? v, [String fallback = '']) => v?.toString() ?? fallback;
String? _strOrNull(Object? v) => v?.toString();
double _num(Object? v, double fallback) => v is num ? v.toDouble() : fallback;
int _int(Object? v, int fallback) => v is num ? v.toInt() : fallback;

IcTextBoxKind _parseTextBoxKind(Object? raw) => switch ('$raw'.toLowerCase()) {
  'search' => IcTextBoxKind.search,
  'number' => IcTextBoxKind.number,
  'secret' => IcTextBoxKind.secret,
  'multiline' => IcTextBoxKind.multiline,
  _ => IcTextBoxKind.text,
};

IcButtonTone _parseButtonTone(Object? variant, Object? tone) => switch ('$variant'.toLowerCase()) {
  'primary' => IcButtonTone.primary,
  'soft' => IcButtonTone.soft,
  'ghost' => IcButtonTone.ghost,
  'dangersecondary' || 'danger' => IcButtonTone.danger,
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
