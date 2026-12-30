import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';
import 'package:intochat_os_flutter_shell/wire/parsers/ui_node_parser.dart';

abstract final class UiShellNodeParser {
  static UiNode? tryParse(String kind, Map<String, dynamic> json) =>
      switch (kind) {
        'headerBar' => HeaderBarUiNode(
          key: _str(json['key']),
          title: _str(json['title']),
          subtitle: _strOrNull(json['subtitle']),
          actions: _nodes(json['actions']),
        ),
        'chatBubble' => ChatBubbleUiNode(
          key: _str(json['key']),
          role: _str(json['role'], 'assistant'),
          text: _str(json['text']),
          authorName: _strOrNull(json['authorName']),
          brandAsset: _strOrNull(json['brandAsset']),
          modelLabel: _strOrNull(json['modelLabel']),
          copyText: _strOrNull(json['copyText']),
          content: _nodes(json['content']),
          failed: json['failed'] == true,
          sending: json['sending'] == true,
          errorText: _strOrNull(json['errorText']),
          attachments: [
            if (json['attachments'] is List)
              for (final a in json['attachments'] as List) '$a',
          ],
          actions: _nodes(json['actions']),
          edited: json['edited'] == true,
          deleted: json['deleted'] == true,
          isEditing: json['isEditing'] == true,
          editSaveLabel: _strOrNull(json['editSaveLabel']),
          onEdit: UiCommand.fromJson(json['onEdit']),
          onSaveEdit: UiCommand.fromJson(json['onSaveEdit']),
          onCancelEdit: UiCommand.fromJson(json['onCancelEdit']),
          onDelete: UiCommand.fromJson(json['onDelete']),
        ),
        'activityCenter' => ActivityCenterUiNode(
          key: _str(json['key']),
          running: _maps(json['running']),
          notifications: _maps(json['notifications']),
          primaryLabel: _strOrNull(json['primaryLabel']),
          open: json['open'] == true,
          onToggle: UiCommand.fromJson(json['onToggle']),
          onAction: UiCommand.fromJson(json['onAction']),
          onMarkRead: UiCommand.fromJson(json['onMarkRead']),
          onMarkAllRead: UiCommand.fromJson(json['onMarkAllRead']),
          onClearNotifications: UiCommand.fromJson(
            json['onClearNotifications'],
          ),
          onOpenActionUrl: UiCommand.fromJson(json['onOpenActionUrl']),
        ),
        _ => null,
      };
}

List<UiNode> _nodes(Object? raw) => [
  if (raw is List)
    for (final item in raw)
      if (item is Map) UiNodeParser.parse(Map<String, dynamic>.from(item)),
];

List<Map<String, dynamic>> _maps(Object? raw) => [
  if (raw is List)
    for (final item in raw)
      if (item is Map) Map<String, dynamic>.from(item),
];

String _str(Object? v, [String fallback = '']) => v?.toString() ?? fallback;
String? _strOrNull(Object? v) => v?.toString();
