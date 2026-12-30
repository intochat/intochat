import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

export 'package:intochat_os_flutter_shell/controls/models/ui_models.dart';

sealed class UiV5AppNode extends UiNode {
  const UiV5AppNode();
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
    this.progress = 0.45,
    this.waveform,
  });
  final String key, clipId, durationLabel;
  final String? transcriptExcerpt;
  final UiCommand? onPlay;
  final double progress;
  final List<double>? waveform;
}

final class ColoredTabStripUiNode extends UiV5AppNode {
  const ColoredTabStripUiNode({
    required this.key,
    required this.tabs,
    required this.onSelect,
    this.onRename,
    this.onClose,
    this.onAdd,
  });
  final String key;
  final List<ColoredTabUiModel> tabs;
  final UiCommand onSelect;
  final UiCommand? onRename, onClose, onAdd;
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
    this.framed = true,
  });
  final String key;
  final List<TreeItemUiModel> items;
  final String? selectedId;
  final UiCommand? onSelect;
  final bool framed;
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

final class FileEntryRowUiNode extends UiV5AppNode {
  const FileEntryRowUiNode({
    required this.key,
    required this.name,
    this.isFolder = false,
    this.iconAsset,
    this.isAppTile = false,
    this.sourceBadge,
    this.sizeLabel,
    this.modifiedLabel,
    this.actionLabel,
    this.selected = false,
    this.onSelect,
    this.onAction,
    this.actionIntent,
    this.onMenu,
  });
  final String key, name;
  final bool isFolder, isAppTile, selected;
  final String? iconAsset, sourceBadge, sizeLabel, modifiedLabel, actionLabel;
  final UiCommand? onSelect, onAction, onMenu;
  final UiIntent? actionIntent;
}

final class FileGridCardUiNode extends UiV5AppNode {
  const FileGridCardUiNode({
    required this.key,
    required this.name,
    this.isFolder = false,
    this.iconAsset,
    this.isAppTile = false,
    this.sourceBadge,
    this.metaLabel,
    this.selected = false,
    this.onSelect,
    this.onMenu,
  });
  final String key, name;
  final bool isFolder, isAppTile, selected;
  final String? iconAsset, sourceBadge, metaLabel;
  final UiCommand? onSelect, onMenu;
}
