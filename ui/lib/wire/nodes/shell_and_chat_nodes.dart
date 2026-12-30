import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

sealed class UiShellChatNode extends UiNode {
  const UiShellChatNode();
}

final class HeaderBarUiNode extends UiShellChatNode {
  const HeaderBarUiNode({
    required this.key,
    required this.title,
    this.subtitle,
    this.actions = const [],
  });

  final String key;
  final String title;
  final String? subtitle;
  final List<UiNode> actions;
}

final class ChatBubbleUiNode extends UiShellChatNode {
  const ChatBubbleUiNode({
    required this.key,
    required this.role,
    required this.text,
    this.authorName,
    this.brandAsset,
    this.modelLabel,
    this.copyText,
    this.content = const [],
    this.failed = false,
    this.sending = false,
    this.errorText,
    this.attachments = const [],
    this.actions = const [],
    this.edited = false,
    this.deleted = false,
    this.isEditing = false,
    this.editSaveLabel,
    this.onEdit,
    this.onSaveEdit,
    this.onCancelEdit,
    this.onDelete,
  });

  final String key;
  final String role;
  final String text;
  final String? authorName;
  final String? brandAsset;
  final String? modelLabel;
  final String? copyText;
  final List<UiNode> content;
  final bool failed;
  final bool sending;
  final String? errorText;
  final List<String> attachments;
  final List<UiNode> actions;
  final bool edited;
  final bool deleted;
  final bool isEditing;
  final String? editSaveLabel;
  final UiCommand? onEdit;
  final UiCommand? onSaveEdit;
  final UiCommand? onCancelEdit;
  final UiCommand? onDelete;
}

final class ActivityCenterUiNode extends UiShellChatNode {
  const ActivityCenterUiNode({
    required this.key,
    this.running = const [],
    this.notifications = const [],
    this.primaryLabel,
    this.open = false,
    this.onToggle,
    this.onAction,
    this.onMarkRead,
    this.onMarkAllRead,
    this.onClearNotifications,
    this.onOpenActionUrl,
  });

  final String key;
  final List<Map<String, dynamic>> running;
  final List<Map<String, dynamic>> notifications;
  final String? primaryLabel;
  final bool open;
  final UiCommand? onToggle;
  final UiCommand? onAction;
  final UiCommand? onMarkRead;
  final UiCommand? onMarkAllRead;
  final UiCommand? onClearNotifications;
  final UiCommand? onOpenActionUrl;
}
