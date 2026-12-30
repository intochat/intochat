/// Pure UI Kit data models — zero SDUI wire (`UiCommand`) or transport dependencies.
final class TaskProgressStepUiModel {
  const TaskProgressStepUiModel({required this.label, required this.status});
  final String label, status;
}

final class ChartSeriesUiModel {
  const ChartSeriesUiModel({
    required this.label,
    required this.value,
    this.target,
  });
  final String label;
  final double value;
  final double? target;
}

final class ColoredTabUiModel {
  const ColoredTabUiModel({
    required this.id,
    required this.label,
    required this.colorHex,
    this.selected = false,
    this.renameable = true,
  });
  final String id, label, colorHex;
  final bool selected, renameable;
}

final class MediaGridItemUiModel {
  const MediaGridItemUiModel({
    required this.id,
    required this.title,
    required this.thumbnailUri,
    this.subtitle,
    this.onSelect,
  });
  final String id, title, thumbnailUri;
  final String? subtitle;
  final Object? onSelect;
}

final class CallDockActionUiModel {
  const CallDockActionUiModel({
    required this.key,
    required this.icon,
    required this.tooltip,
    this.label,
    this.tone = 'neutral',
    this.command,
    this.intent,
  });
  final String key, icon, tooltip, tone;
  final String? label;
  final Object? command;
  final Object? intent;
}

final class GraphNodeItemUiModel {
  const GraphNodeItemUiModel({
    required this.id,
    required this.label,
    required this.tone,
    required this.x,
    required this.y,
  });
  final String id, label, tone;
  final double x, y;
}

final class GraphEdgeItemUiModel {
  const GraphEdgeItemUiModel({
    required this.fromId,
    required this.toId,
    required this.label,
  });
  final String fromId, toId, label;
}

final class FilterChipItemUiModel {
  const FilterChipItemUiModel({
    required this.id,
    required this.label,
    this.selected = false,
    this.count,
    this.colorHex,
  });
  final String id, label;
  final bool selected;
  final int? count;
  final String? colorHex;
}

final class TreeItemUiModel {
  const TreeItemUiModel({
    required this.id,
    required this.label,
    this.icon,
    this.brandAsset,
    this.badge,
    this.expanded = true,
    this.children = const [],
  });
  final String id, label;
  final String? icon, brandAsset, badge;
  final bool expanded;
  final List<TreeItemUiModel> children;
}

final class PropertyGridRowUiModel {
  const PropertyGridRowUiModel({
    required this.label,
    required this.value,
    this.copyable = false,
    this.badge,
  });
  final String label, value;
  final bool copyable;
  final String? badge;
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
  final Object? onSelect;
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
