import '../design/ic_palette.dart';
import '../kit/ic_content.dart';
import '../kit/ic_select.dart';
import '../kit/ic_tabs.dart';
import '../kit/ic_text_box.dart';
import 'ui_command.dart';
import 'ui_node_parser.dart';

export 'ui_command.dart';

sealed class UiNode {
  const UiNode();

  static UiNode parse(Map<String, dynamic> json) => UiNodeParser.parse(json);
}

final class PanelUiNode extends UiNode {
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

final class SplitPaneUiNode extends UiNode {
  const SplitPaneUiNode({
    required this.leading,
    required this.trailing,
    required this.ratio,
    required this.leadingExtent,
    required this.gap,
  });
  final UiNode leading, trailing;
  final double ratio, leadingExtent, gap;
}

final class GridUiNode extends UiNode {
  const GridUiNode({
    required this.columns,
    required this.gap,
    required this.children,
  });
  final int columns;
  final double gap;
  final List<UiNode> children;
}

final class ColumnUiNode extends UiNode {
  const ColumnUiNode({
    required this.gap,
    required this.padding,
    required this.children,
  });
  final double gap, padding;
  final List<UiNode> children;
}

final class RowUiNode extends UiNode {
  const RowUiNode({
    required this.gap,
    required this.padding,
    required this.children,
  });
  final double gap, padding;
  final List<UiNode> children;
}

final class DividerUiNode extends UiNode {
  const DividerUiNode({this.label});
  final String? label;
}

final class TextBoxUiNode extends UiNode {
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
    this.onSubmit,
  });
  final String key, label;
  final IcTextBoxKind kind;
  final String? value, placeholder, helper, error;
  final bool liveChange, enabled;
  final UiCommand? onSubmit;
}

final class ButtonUiNode extends UiNode {
  const ButtonUiNode({
    required this.key,
    required this.label,
    this.icon,
    required this.tone,
    required this.enabled,
    required this.loading,
    this.command,
    this.intent,
  });
  final String key, label;
  final String? icon;
  final IcButtonTone tone;
  final bool enabled, loading;
  final UiCommand? command;
  final UiIntent? intent;
}

final class IconButtonUiNode extends UiNode {
  const IconButtonUiNode({
    required this.key,
    required this.icon,
    required this.tooltip,
    required this.enabled,
    this.command,
    this.intent,
  });
  final String key, icon, tooltip;
  final bool enabled;
  final UiCommand? command;
  final UiIntent? intent;
}

final class ToggleUiNode extends UiNode {
  const ToggleUiNode({
    required this.key,
    required this.label,
    required this.isOn,
    this.help,
    required this.enabled,
    this.onToggle,
  });
  final String key, label;
  final bool isOn, enabled;
  final String? help;
  final UiCommand? onToggle;
}

final class CheckBoxUiNode extends UiNode {
  const CheckBoxUiNode({
    required this.key,
    required this.label,
    required this.isOn,
    required this.enabled,
    this.onToggle,
  });
  final String key, label;
  final bool isOn, enabled;
  final UiCommand? onToggle;
}

final class SelectUiNode extends UiNode {
  const SelectUiNode({
    required this.key,
    required this.label,
    this.selectedId,
    required this.enabled,
    required this.options,
    this.onSelect,
  });
  final String key, label;
  final String? selectedId;
  final bool enabled;
  final List<IcSelectOption> options;
  final UiCommand? onSelect;
}

final class SliderUiNode extends UiNode {
  const SliderUiNode({
    required this.key,
    required this.label,
    required this.value,
    required this.min,
    required this.max,
    required this.step,
    required this.enabled,
    this.onChange,
  });
  final String key, label;
  final double value, min, max, step;
  final bool enabled;
  final UiCommand? onChange;
}

final class TabsUiNode extends UiNode {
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

final class DataTableUiNode extends UiNode {
  const DataTableUiNode({
    required this.title,
    required this.columns,
    required this.rows,
    this.select,
  });
  final String title;
  final List<String> columns;
  final List<List<String>> rows;
  final UiCommand? select;
}

final class BadgeUiNode extends UiNode {
  const BadgeUiNode({required this.label, required this.tone, this.icon});
  final String label;
  final IcStatusTone tone;
  final String? icon;
}

final class StatusPillUiNode extends UiNode {
  const StatusPillUiNode({required this.label, required this.tone, this.icon});
  final String label;
  final IcStatusTone tone;
  final String? icon;
}

final class HeadingUiNode extends UiNode {
  const HeadingUiNode({
    required this.value,
    required this.level,
    this.subtitle,
  });
  final String value;
  final int level;
  final String? subtitle;
}

final class TextUiNode extends UiNode {
  const TextUiNode({
    required this.value,
    this.tone = 'neutral',
    this.mono = false,
  });
  final String value, tone;
  final bool mono;
}

final class MarkdownUiNode extends UiNode {
  const MarkdownUiNode({required this.value});
  final String value;
}

final class CodeBlockUiNode extends UiNode {
  const CodeBlockUiNode({
    required this.code,
    required this.language,
    this.title,
    required this.allowCopy,
    required this.maxHeight,
  });
  final String code, language;
  final String? title;
  final bool allowCopy;
  final double maxHeight;
}

final class ApprovalCardUiNode extends UiNode {
  const ApprovalCardUiNode({
    required this.key,
    required this.id,
    required this.title,
    required this.summary,
    required this.status,
    required this.rows,
  });
  final String key, id, title, summary, status;
  final List<IcApprovalRow> rows;
}

final class EmptyStateUiNode extends UiNode {
  const EmptyStateUiNode({required this.title, this.body});
  final String title;
  final String? body;
}

final class NeuronRefUiNode extends UiNode {
  const NeuronRefUiNode({required this.refKind, required this.neuronUri});
  final String refKind, neuronUri;
}

final class MasterDetailUiNode extends UiNode {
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

final class ListItemUiNode extends UiNode {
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
  });
  final String key, title;
  final String? subtitle, icon, brandAsset, trailingBadge;
  final IcStatusTone trailingTone;
  final bool selected;
  final UiCommand? onSelect;
}

final class SettingRowUiNode extends UiNode {
  const SettingRowUiNode({
    required this.key,
    required this.title,
    this.description,
    this.icon,
    required this.control,
  });
  final String key, title;
  final String? description, icon;
  final UiNode control;
}

final class InlineSaveUiNode extends UiNode {
  const InlineSaveUiNode({
    required this.key,
    required this.label,
    required this.value,
    this.placeholder,
    required this.enabled,
    this.onSave,
  });
  final String key, label, value;
  final String? placeholder;
  final bool enabled;
  final UiCommand? onSave;
}

final class BannerUiNode extends UiNode {
  const BannerUiNode({
    required this.key,
    required this.message,
    required this.tone,
    this.title,
    this.action,
  });
  final String key, message;
  final IcStatusTone tone;
  final String? title;
  final UiNode? action;
}

final class LottieUiNode extends UiNode {
  const LottieUiNode({
    required this.key,
    required this.source,
    this.stateMarker,
    required this.width,
    required this.height,
    required this.loop,
    required this.autoplay,
    required this.speed,
    this.fallbackIcon,
    this.semanticsLabel,
  });
  final String key, source;
  final String? stateMarker, fallbackIcon, semanticsLabel;
  final double width, height, speed;
  final bool loop, autoplay;
}

final class ViewportUiNode extends UiNode {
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
