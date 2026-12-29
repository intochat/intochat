import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

abstract final class UiFeedbackNodeParser {
  static UiNode? tryParse(String kind, Map<String, dynamic> json) =>
      switch (kind) {
        'progressBar' => ProgressBarUiNode(
          key: _str(json['key']),
          value: json['value'] is num ? (json['value'] as num).toDouble() : null,
          label: _strOrNull(json['label']),
          showLabel: json['showLabel'] != false,
          tone: _tone(json['tone']),
          height: _num(json['height'], 6),
          animate: json['animate'] != false,
        ),
        'progressRing' => ProgressRingUiNode(
          key: _str(json['key']),
          size: _num(json['size'], 24),
          value: json['value'] is num ? (json['value'] as num).toDouble() : null,
          tone: _tone(json['tone']),
          strokeWidth: json['strokeWidth'] is num
              ? (json['strokeWidth'] as num).toDouble()
              : null,
          animate: json['animate'] != false,
        ),
        'toast' => ToastUiNode(
          key: _str(json['key']),
          message: _str(json['message']),
          tone: _tone(json['tone']),
          actionLabel: _strOrNull(json['actionLabel']),
          onAction: UiCommand.fromJson(json['onAction']),
          onDismiss: UiCommand.fromJson(json['onDismiss']),
          progress: json['progress'] is num
              ? (json['progress'] as num).toDouble()
              : null,
        ),
        'settingSection' => SettingSectionUiNode(
          key: _str(json['key']),
          children: _nodes(json['children']),
          eyebrow: _strOrNull(json['eyebrow']),
          footer: _node(json['footer']),
        ),
        'contentDialog' => ContentDialogUiNode(
          key: _str(json['key']),
          title: _str(json['title']),
          body: _strOrNull(json['body']),
          content: _node(json['content']),
          actions: _nodes(json['actions']),
          width: _num(json['width'], 360),
        ),
        'infoBadge' => InfoBadgeUiNode(
          count: json['count'] is num ? (json['count'] as num).toInt() : null,
          maxCount: json['maxCount'] is num
              ? (json['maxCount'] as num).toInt()
              : 99,
          label: _strOrNull(json['label']),
          tone: _tone(json['tone']),
        ),
        'brandAvatar' => BrandAvatarUiNode(
          monogram: _str(json['monogram'], 'IC|'),
          size: _num(json['size'], 32),
        ),
        'hydrationBanner' => HydrationBannerUiNode(
          key: _str(json['key']),
          modelName: _str(json['modelName']),
          progress: _num(json['progress'], 0),
          isReady: json['isReady'] == true,
          isVerifying: json['isVerifying'] == true,
          speedLabel: _strOrNull(json['speedLabel']),
          etaLabel: _strOrNull(json['etaLabel']),
          onInstantBridge: UiCommand.fromJson(json['onInstantBridge']),
          onImportOfflinePack: UiCommand.fromJson(json['onImportOfflinePack']),
          onDismiss: UiCommand.fromJson(json['onDismiss']),
        ),
        'menuAnchor' => MenuAnchorUiNode(
          key: _str(json['key']),
          trigger: _node(json['trigger']) ?? const EmptyStateUiNode(title: ''),
          items: _menuItems(json['items']),
          onSelect: UiCommand.fromJson(json['onSelect']),
        ),
        _ => null,
      };
}

List<MenuItemUiModel> _menuItems(Object? raw) => [
  for (final item in _list(raw))
    if (item is Map)
      MenuItemUiModel(
        id: _str(item['id']),
        label: _str(item['label']),
        icon: _strOrNull(item['icon']),
        shortcut: _strOrNull(item['shortcut']),
        danger: item['danger'] == true,
        dividerBefore: item['dividerBefore'] == true,
        disabled: item['disabled'] == true,
        submenu: _menuItems(item['submenu']),
        command: UiCommand.fromJson(item['command']),
      ),
];

UiNode? _node(Object? v) =>
    v is Map ? UiNode.parse(Map<String, dynamic>.from(v)) : null;
List<Object?> _list(Object? v) => v is List ? v : const [];
List<UiNode> _nodes(Object? v) => [
  for (final item in _list(v))
    if (item is Map) UiNode.parse(Map<String, dynamic>.from(item)),
];
String _str(Object? v, [String fallback = '']) => v?.toString() ?? fallback;
String? _strOrNull(Object? v) => v?.toString();
double _num(Object? v, double fallback) => v is num ? v.toDouble() : fallback;

IcStatusTone _tone(Object? raw) => switch ('$raw'.toLowerCase()) {
  'done' || 'ok' || 'success' => IcStatusTone.done,
  'working' || 'thinking' || 'pending' => IcStatusTone.thinking,
  'error' || 'fault' || 'danger' => IcStatusTone.fault,
  'accent' || 'info' => IcStatusTone.accent,
  _ => IcStatusTone.neutral,
};
