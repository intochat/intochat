import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_approval_card.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_select.dart';
import 'package:intochat_os_flutter_shell/controls/navigation/ic_tabs.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_text_box.dart';
import 'package:intochat_os_flutter_shell/wire/ui_command.dart';
import 'package:intochat_os_flutter_shell/wire/parsers/ui_node_parser.dart';

export 'package:intochat_os_flutter_shell/wire/ui_command.dart';
export 'package:intochat_os_flutter_shell/wire/nodes/data_nodes.dart';
export 'package:intochat_os_flutter_shell/wire/nodes/layout_nodes.dart';
export 'package:intochat_os_flutter_shell/wire/nodes/control_nodes.dart';
export 'package:intochat_os_flutter_shell/wire/nodes/shell_and_chat_nodes.dart';
export 'package:intochat_os_flutter_shell/wire/nodes/feedback_and_chrome_nodes.dart';
export 'package:intochat_os_flutter_shell/wire/nodes/v18_nodes.dart';

abstract class UiNode {
  const UiNode({this.tabIndex});

  final int? tabIndex;

  static UiNode parse(Map<String, dynamic> json) => UiNodeParser.parse(json);
}

sealed class UiCoreNode extends UiNode {
  const UiCoreNode({super.tabIndex});
}

final class PanelUiNode extends UiCoreNode {
  const PanelUiNode({
    required this.key,
    this.title,
    this.subtitle,
    required this.surface,
    required this.padding,
    required this.children,
  });
  final String key, surface;
  final String? title, subtitle;
  final double padding;
  final List<UiNode> children;
}

final class SplitPaneUiNode extends UiCoreNode {
  const SplitPaneUiNode({
    required this.leading,
    required this.trailing,
    required this.ratio,
    required this.leadingExtent,
    required this.gap,
    this.shellFrame = false,
  });
  final UiNode leading, trailing;
  final double ratio, leadingExtent, gap;
  final bool shellFrame;
}

final class GridUiNode extends UiCoreNode {
  const GridUiNode({
    required this.columns,
    required this.gap,
    required this.children,
  });
  final int columns;
  final double gap;
  final List<UiNode> children;
}

final class ColumnUiNode extends UiCoreNode {
  const ColumnUiNode({
    required this.gap,
    required this.padding,
    required this.children,
    this.extents,
    this.align,
    this.maxWidth,
  });
  final double gap, padding;
  final List<double>? extents;
  final String? align;
  final double? maxWidth;
  final List<UiNode> children;
}

final class RowUiNode extends UiCoreNode {
  const RowUiNode({
    required this.gap,
    required this.padding,
    required this.children,
    this.extents,
    this.justify,
  });
  final double gap, padding;
  final List<double>? extents;
  final String? justify;
  final List<UiNode> children;
}

final class DividerUiNode extends UiCoreNode {
  const DividerUiNode({this.label});
  final String? label;
}

final class TextBoxUiNode extends UiCoreNode {
  const TextBoxUiNode({
    required this.key,
    required this.label,
    required this.kind,
    this.value,
    this.placeholder,
    this.helper,
    this.error,
    required this.liveChange,
    required this.enabled,
    this.visible = true,
    this.tooltip,
    this.onSubmit,
    this.onChange,
    this.maxLength,
    this.shortcutHint,
    this.sealed = false,
    this.autofocus = false,
    super.tabIndex,
  });
  final String key, label;
  final IcTextBoxKind kind;
  final String? value, placeholder, helper, error, shortcutHint, tooltip;
  final int? maxLength;
  final bool liveChange, enabled, visible, sealed, autofocus;
  final UiCommand? onSubmit, onChange;
}

final class ButtonUiNode extends UiCoreNode {
  const ButtonUiNode({
    required this.key,
    required this.label,
    this.icon,
    required this.tone,
    this.size = IcControlSize.md,
    required this.enabled,
    this.visible = true,
    this.tooltip,
    required this.loading,
    this.expand = false,
    this.command,
    this.intent,
  });
  final String key, label;
  final String? icon, tooltip;
  final IcButtonTone tone;
  final IcControlSize size;
  final bool enabled, visible, loading, expand;
  final UiCommand? command;
  final UiIntent? intent;
}

final class IconButtonUiNode extends UiCoreNode {
  const IconButtonUiNode({
    required this.key,
    required this.icon,
    required this.tooltip,
    this.tone = IcButtonTone.ghost,
    this.size,
    required this.enabled,
    this.visible = true,
    this.command,
    this.intent,
  });
  final String key, icon, tooltip;
  final IcButtonTone tone;
  final IcControlSize? size;
  final bool enabled, visible;
  final UiCommand? command;
  final UiIntent? intent;
}

final class ToggleUiNode extends UiCoreNode {
  const ToggleUiNode({
    required this.key,
    required this.label,
    required this.isOn,
    this.help,
    required this.enabled,
    this.visible = true,
    this.tooltip,
    this.onToggle,
  });
  final String key, label;
  final bool isOn, enabled, visible;
  final String? help, tooltip;
  final UiCommand? onToggle;
}

final class CheckBoxUiNode extends UiCoreNode {
  const CheckBoxUiNode({
    required this.key,
    required this.label,
    required this.isOn,
    required this.enabled,
    this.visible = true,
    this.indeterminate = false,
    this.tooltip,
    this.onToggle,
  });
  final String key, label;
  final bool isOn, enabled, visible, indeterminate;
  final String? tooltip;
  final UiCommand? onToggle;
}

final class SelectUiNode extends UiCoreNode {
  const SelectUiNode({
    required this.key,
    required this.label,
    this.selectedId,
    required this.enabled,
    this.visible = true,
    this.searchable = false,
    this.showLabel = true,
    this.tooltip,
    required this.options,
    this.onSelect,
  });
  final String key, label;
  final String? selectedId, tooltip;
  final bool enabled, visible, searchable, showLabel;
  final List<IcSelectOption> options;
  final UiCommand? onSelect;
}

final class SliderUiNode extends UiCoreNode {
  const SliderUiNode({
    required this.key,
    required this.label,
    required this.value,
    required this.min,
    required this.max,
    required this.step,
    required this.enabled,
    this.visible = true,
    this.tooltip,
    this.onChange,
  });
  final String key, label;
  final double value, min, max, step;
  final bool enabled, visible;
  final String? tooltip;
  final UiCommand? onChange;
}

final class TabsUiNode extends UiCoreNode {
  const TabsUiNode({
    required this.key,
    this.selectedId,
    required this.items,
    this.onSelect,
  });
  final String key;
  final String? selectedId;
  final List<IcTabItem> items;
  final UiCommand? onSelect;
}

final class DataTableUiNode extends UiCoreNode {
  const DataTableUiNode({
    this.key = '',
    required this.title,
    required this.columns,
    required this.rows,
    this.select,
    this.sortColumn,
    this.sortAscending = true,
    this.onSortColumn,
  });
  final String key, title;
  final List<String> columns;
  final List<List<String>> rows;
  final UiCommand? select, onSortColumn;
  final String? sortColumn;
  final bool sortAscending;
}

final class BadgeUiNode extends UiCoreNode {
  const BadgeUiNode({required this.label, required this.tone, this.icon});
  final String label;
  final IcStatusTone tone;
  final String? icon;
}

final class StatusPillUiNode extends UiCoreNode {
  const StatusPillUiNode({required this.label, required this.tone, this.icon});
  final String label;
  final IcStatusTone tone;
  final String? icon;
}

final class HeadingUiNode extends UiCoreNode {
  const HeadingUiNode({
    required this.value,
    required this.level,
    this.subtitle,
  });
  final String value;
  final int level;
  final String? subtitle;
}

final class TextUiNode extends UiCoreNode {
  const TextUiNode({
    required this.value,
    this.tone = 'neutral',
    this.mono = false,
    this.tabular = false,
    this.size,
    this.role,
  });
  final String value, tone;
  final bool mono, tabular;
  final double? size;
  final String? role;
}

final class MarkdownUiNode extends UiCoreNode {
  const MarkdownUiNode({required this.value, this.editorial = false});
  final String value;
  final bool editorial;
}

final class CodeBlockUiNode extends UiCoreNode {
  const CodeBlockUiNode({
    required this.code,
    required this.language,
    this.title,
    this.showLineNumbers = true,
    required this.allowCopy,
    required this.maxHeight,
    this.isDiff = false,
  });
  final String code, language;
  final String? title;
  final bool showLineNumbers, allowCopy, isDiff;
  final double maxHeight;
}

final class ApprovalCardUiNode extends UiCoreNode {
  const ApprovalCardUiNode({
    required this.key,
    required this.id,
    required this.title,
    required this.summary,
    required this.status,
    required this.rows,
    this.icon,
    this.capabilityLabel,
    this.onApprove,
    this.onReject,
    this.approveLabel,
    this.rejectLabel,
  });
  final String key, id, title, summary, status;
  final String? icon, capabilityLabel, approveLabel, rejectLabel;
  final UiCommand? onApprove, onReject;
  final List<IcApprovalRow> rows;
}

final class EmptyStateUiNode extends UiCoreNode {
  const EmptyStateUiNode({
    required this.title,
    this.body,
    this.icon,
    this.lottieSource,
    this.framed = true,
    this.suggestions = const [],
  });
  final String title;
  final String? body, icon, lottieSource;
  final bool framed;
  final List<UiNode> suggestions;
}

final class NeuronRefUiNode extends UiCoreNode {
  const NeuronRefUiNode({required this.refKind, required this.neuronUri});
  final String refKind, neuronUri;
}

final class MasterDetailUiNode extends UiCoreNode {
  const MasterDetailUiNode({
    required this.key,
    required this.master,
    required this.detail,
    required this.masterWidth,
    this.searchKey,
    this.searchValue,
    this.searchPlaceholder,
    this.onSearch,
  });
  final String key;
  final List<UiNode> master, detail;
  final double masterWidth;
  final String? searchKey, searchValue, searchPlaceholder;
  final UiCommand? onSearch;
}

final class ListItemUiNode extends UiCoreNode {
  const ListItemUiNode({
    required this.key,
    required this.title,
    this.subtitle,
    this.icon,
    this.brandAsset,
    this.trailingBadge,
    required this.trailingTone,
    required this.selected,
    this.onSelect,
    this.intent,
    this.compact = false,
    this.caretIndicator = false,
    this.onTrailingAction,
    this.trailingActionIcon,
    this.trailingActionTooltip,
  });
  final String key, title;
  final String? subtitle, icon, brandAsset, trailingBadge;
  final String? trailingActionIcon, trailingActionTooltip;
  final IcStatusTone trailingTone;
  final bool selected, compact, caretIndicator;
  final UiCommand? onSelect, onTrailingAction;
  final UiIntent? intent;
}

final class SettingRowUiNode extends UiCoreNode {
  const SettingRowUiNode({
    required this.key,
    required this.title,
    this.description,
    this.icon,
    this.showDivider = true,
    required this.control,
  });
  final String key, title;
  final String? description, icon;
  final bool showDivider;
  final UiNode control;
}

final class InlineSaveUiNode extends UiCoreNode {
  const InlineSaveUiNode({
    required this.key,
    required this.label,
    required this.value,
    this.placeholder,
    required this.enabled,
    this.visible = true,
    this.onSave,
  });
  final String key, label, value;
  final String? placeholder;
  final bool enabled, visible;
  final UiCommand? onSave;
}

final class BannerUiNode extends UiCoreNode {
  const BannerUiNode({
    required this.key,
    required this.message,
    required this.tone,
    this.title,
    this.icon,
    this.action,
    this.secondaryAction,
    this.onDismiss,
  });
  final String key, message;
  final IcStatusTone tone;
  final String? title, icon;
  final UiNode? action;
  final UiNode? secondaryAction;
  final UiCommand? onDismiss;
}

final class LottieUiNode extends UiCoreNode {
  const LottieUiNode({
    required this.key,
    required this.source,
    this.stateMarker,
    this.loopMarker,
    this.adaptThemeColors = false,
    this.colorPalette,
    required this.width,
    required this.height,
    required this.loop,
    required this.autoplay,
    required this.speed,
    this.fallbackIcon,
    this.semanticsLabel,
  });
  final String key, source;
  final String? stateMarker, loopMarker, fallbackIcon, semanticsLabel;
  final bool adaptThemeColors;
  final Map<String, String>? colorPalette;
  final double width, height, speed;
  final bool loop, autoplay;
}

final class ViewportUiNode extends UiCoreNode {
  const ViewportUiNode({
    required this.key,
    required this.studioId,
    required this.embedUrl,
    this.documentPath,
    required this.allowPopOut,
  });
  final String key, studioId, embedUrl;
  final String? documentPath;
  final bool allowPopOut;
}
