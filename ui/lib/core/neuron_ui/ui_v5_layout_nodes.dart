import 'ui_node.dart';

sealed class UiV5LayoutNode extends UiNode {
  const UiV5LayoutNode();
}

final class NavItemUiModel {
  const NavItemUiModel({
    required this.id,
    required this.label,
    required this.icon,
    this.selected = false,
    this.danger = false,
    this.dividerBefore = false,
    this.onSelect,
  });

  final String id, label, icon;
  final bool selected, danger, dividerBefore;
  final UiCommand? onSelect;
}

final class BreadcrumbItemUiModel {
  const BreadcrumbItemUiModel({
    required this.id,
    required this.label,
    this.icon,
  });

  final String id, label;
  final String? icon;
}

final class NavigationViewUiNode extends UiV5LayoutNode {
  const NavigationViewUiNode({
    required this.key,
    required this.items,
    required this.content,
    this.sidebarWidth = 248,
    this.searchKey,
    this.searchValue,
    this.searchPlaceholder,
    this.onSearch,
    this.onSelect,
  });

  final String key;
  final List<NavItemUiModel> items;
  final UiNode content;
  final double sidebarWidth;
  final String? searchKey, searchValue, searchPlaceholder;
  final UiCommand? onSearch, onSelect;
}

final class DockPanelUiNode extends UiV5LayoutNode {
  const DockPanelUiNode({
    required this.key,
    required this.center,
    this.top,
    this.bottom,
    this.left,
    this.right,
    this.gap = 0,
  });

  final String key;
  final UiNode center;
  final UiNode? top, bottom, left, right;
  final double gap;
}

final class ModalOverlayUiNode extends UiV5LayoutNode {
  const ModalOverlayUiNode({
    required this.key,
    required this.title,
    required this.content,
    this.width = 520,
    this.secureCaptureGuard = false,
    this.onClose,
  });

  final String key, title;
  final UiNode content;
  final double width;
  final bool secureCaptureGuard;
  final UiCommand? onClose;
}

final class DrawerUiNode extends UiV5LayoutNode {
  const DrawerUiNode({
    required this.key,
    required this.title,
    required this.content,
    this.width = 380,
    this.onClose,
  });

  final String key, title;
  final UiNode content;
  final double width;
  final UiCommand? onClose;
}

final class PopoverUiNode extends UiV5LayoutNode {
  const PopoverUiNode({
    required this.key,
    required this.anchor,
    required this.content,
    this.open = false,
    this.onDismiss,
  });

  final String key;
  final UiNode anchor, content;
  final bool open;
  final UiCommand? onDismiss;
}

final class ScrollViewerUiNode extends UiV5LayoutNode {
  const ScrollViewerUiNode({
    required this.key,
    required this.child,
    this.maxContentWidth,
    this.padding = 0,
  });

  final String key;
  final UiNode child;
  final double? maxContentWidth;
  final double padding;
}

final class ExpanderUiNode extends UiV5LayoutNode {
  const ExpanderUiNode({
    required this.key,
    required this.title,
    required this.content,
    this.expanded = false,
    this.subtitle,
    this.icon,
    this.onToggle,
  });

  final String key, title;
  final UiNode content;
  final bool expanded;
  final String? subtitle, icon;
  final UiCommand? onToggle;
}

final class CommandBarUiNode extends UiV5LayoutNode {
  const CommandBarUiNode({
    required this.key,
    required this.primary,
    this.secondary = const [],
  });

  final String key;
  final List<UiNode> primary, secondary;
}

final class BreadcrumbBarUiNode extends UiV5LayoutNode {
  const BreadcrumbBarUiNode({
    required this.key,
    required this.segments,
    this.onSelect,
  });

  final String key;
  final List<BreadcrumbItemUiModel> segments;
  final UiCommand? onSelect;
}

final class StatusBarUiNode extends UiV5LayoutNode {
  const StatusBarUiNode({
    required this.key,
    required this.leading,
    required this.trailing,
  });

  final String key;
  final List<UiNode> leading, trailing;
}
