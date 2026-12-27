import 'ui_node.dart';

sealed class UiV5AppNode extends UiNode {
  const UiV5AppNode();
}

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
  final UiCommand? onSelect;
}

final class CallDockActionUiModel {
  const CallDockActionUiModel({
    required this.key,
    required this.icon,
    required this.tooltip,
    this.label,
    this.tone = 'neutral',
    this.command,
  });
  final String key, icon, tooltip, tone;
  final String? label;
  final UiCommand? command;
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

final class BrandIconUiNode extends UiV5AppNode {
  const BrandIconUiNode({
    required this.key,
    required this.assetId,
    this.size = 24,
    this.isAppTile = false,
  });
  final String key, assetId;
  final double size;
  final bool isAppTile;
}

final class KeyCapUiNode extends UiV5AppNode {
  const KeyCapUiNode({required this.label, this.flat = false, this.keys});
  final String label;
  final bool flat;
  final List<String>? keys;
}

final class HyperlinkPillUiNode extends UiV5AppNode {
  const HyperlinkPillUiNode({
    required this.key,
    required this.label,
    this.appIcon,
    this.brandAsset,
    this.inlineLink = false,
    this.intent,
    this.command,
  });
  final String key, label;
  final String? appIcon, brandAsset;
  final bool inlineLink;
  final UiIntent? intent;
  final UiCommand? command;
}

final class TaskProgressCardUiNode extends UiV5AppNode {
  const TaskProgressCardUiNode({
    required this.key,
    required this.title,
    required this.steps,
    this.collapsible = true,
  });
  final String key, title;
  final List<TaskProgressStepUiModel> steps;
  final bool collapsible;
}

final class ChartCardUiNode extends UiV5AppNode {
  const ChartCardUiNode({
    required this.key,
    required this.title,
    required this.chartKind,
    required this.series,
    this.action,
  });
  final String key, title, chartKind;
  final List<ChartSeriesUiModel> series;
  final UiNode? action;
}

final class MarkdrawCardUiNode extends UiV5AppNode {
  const MarkdrawCardUiNode({
    required this.key,
    required this.diagramId,
    required this.revision,
    required this.svgMarkup,
    this.openAction,
  });
  final String key, diagramId, svgMarkup;
  final int revision;
  final UiNode? openAction;
}

final class VoiceClipCardUiNode extends UiV5AppNode {
  const VoiceClipCardUiNode({
    required this.key,
    required this.clipId,
    required this.durationLabel,
    this.transcriptExcerpt,
    this.onPlay,
  });
  final String key, clipId, durationLabel;
  final String? transcriptExcerpt;
  final UiCommand? onPlay;
}

final class ColoredTabStripUiNode extends UiV5AppNode {
  const ColoredTabStripUiNode({
    required this.key,
    required this.tabs,
    required this.onSelect,
    this.onRename,
  });
  final String key;
  final List<ColoredTabUiModel> tabs;
  final UiCommand onSelect;
  final UiCommand? onRename;
}

final class MediaGridUiNode extends UiV5AppNode {
  const MediaGridUiNode({
    required this.key,
    required this.items,
    this.columns = 3,
  });
  final String key;
  final List<MediaGridItemUiModel> items;
  final int columns;
}

final class CallDockUiNode extends UiV5AppNode {
  const CallDockUiNode({required this.key, required this.actions});
  final String key;
  final List<CallDockActionUiModel> actions;
}

final class GraphCanvasUiNode extends UiV5AppNode {
  const GraphCanvasUiNode({
    required this.key,
    required this.queryText,
    required this.nodes,
    required this.edges,
  });
  final String key, queryText;
  final List<GraphNodeItemUiModel> nodes;
  final List<GraphEdgeItemUiModel> edges;
}

final class FilterChipBarUiNode extends UiV5AppNode {
  const FilterChipBarUiNode({
    required this.key,
    required this.chips,
    required this.onToggle,
    this.onClearAll,
  });
  final String key;
  final List<FilterChipItemUiModel> chips;
  final UiCommand onToggle;
  final UiCommand? onClearAll;
}

final class TreeViewUiNode extends UiV5AppNode {
  const TreeViewUiNode({
    required this.key,
    required this.items,
    this.selectedId,
    this.onSelect,
  });
  final String key;
  final List<TreeItemUiModel> items;
  final String? selectedId;
  final UiCommand? onSelect;
}

final class PropertyGridUiNode extends UiV5AppNode {
  const PropertyGridUiNode({
    required this.key,
    required this.entries,
    this.title,
  });
  final String key;
  final List<PropertyGridRowUiModel> entries;
  final String? title;
}

final class MetricCardUiNode extends UiV5AppNode {
  const MetricCardUiNode({
    required this.key,
    required this.label,
    required this.value,
    this.delta,
    this.deltaTone = 'neutral',
    this.icon,
  });
  final String key, label, value, deltaTone;
  final String? delta, icon;
}
