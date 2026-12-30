import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_chat_composer.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_select.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

sealed class UiV8ControlNode extends UiNode {
  const UiV8ControlNode();
}

final class MenuItemUiModel {
  const MenuItemUiModel({
    required this.id,
    required this.label,
    this.icon,
    this.shortcut,
    this.danger = false,
    this.dividerBefore = false,
    this.disabled = false,
    this.submenu = const [],
    this.command,
  });

  final String id, label;
  final String? icon, shortcut;
  final bool danger, dividerBefore, disabled;
  final List<MenuItemUiModel> submenu;
  final UiCommand? command;
}

final class ButtonGroupItemUiModel {
  const ButtonGroupItemUiModel({
    required this.id,
    required this.label,
    this.icon,
    this.disabled = false,
  });

  final String id, label;
  final String? icon;
  final bool disabled;
}

final class ToggleButtonUiNode extends UiV8ControlNode {
  const ToggleButtonUiNode({
    required this.key,
    required this.label,
    required this.isPressed,
    this.icon,
    this.onToggle,
    this.enabled = true,
    this.visible = true,
    this.tooltip,
    this.size = IcControlSize.md,
  });

  final String key, label;
  final bool isPressed, enabled, visible;
  final String? icon, tooltip;
  final IcControlSize size;
  final UiCommand? onToggle;
}

final class SplitButtonUiNode extends UiV8ControlNode {
  const SplitButtonUiNode({
    required this.key,
    required this.label,
    this.tone = IcButtonTone.secondary,
    this.icon,
    required this.items,
    this.command,
    this.onSelectItem,
    this.enabled = true,
    this.visible = true,
    this.tooltip,
    this.size = IcControlSize.md,
    this.loading = false,
  });

  final String key, label;
  final IcButtonTone tone;
  final String? icon, tooltip;
  final List<MenuItemUiModel> items;
  final UiCommand? command, onSelectItem;
  final bool enabled, visible, loading;
  final IcControlSize size;
}

final class DropDownButtonUiNode extends UiV8ControlNode {
  const DropDownButtonUiNode({
    required this.key,
    required this.label,
    this.tone = IcButtonTone.secondary,
    this.icon,
    required this.items,
    this.onSelectItem,
    this.enabled = true,
    this.visible = true,
    this.tooltip,
    this.size = IcControlSize.md,
  });

  final String key, label;
  final IcButtonTone tone;
  final String? icon, tooltip;
  final List<MenuItemUiModel> items;
  final UiCommand? onSelectItem;
  final bool enabled, visible;
  final IcControlSize size;
}

final class ButtonGroupUiNode extends UiV8ControlNode {
  const ButtonGroupUiNode({
    required this.key,
    required this.items,
    this.selectedId,
    this.onSelect,
    this.enabled = true,
    this.visible = true,
    this.tooltip,
    this.size = IcControlSize.md,
  });

  final String key;
  final List<ButtonGroupItemUiModel> items;
  final String? selectedId, tooltip;
  final UiCommand? onSelect;
  final bool enabled, visible;
  final IcControlSize size;
}

final class MenuFlyoutUiNode extends UiV8ControlNode {
  const MenuFlyoutUiNode({
    required this.key,
    required this.items,
    this.onSelect,
    this.open = true,
  });

  final String key;
  final List<MenuItemUiModel> items;
  final UiCommand? onSelect;
  final bool open;
}

final class SearchBoxUiNode extends UiV8ControlNode {
  const SearchBoxUiNode({
    required this.key,
    this.value,
    this.placeholder,
    this.shortcutHint,
    this.liveChange = false,
    this.onSubmit,
    this.onChange,
    this.enabled = true,
    this.visible = true,
    this.tooltip,
    this.autofocus = false,
  });

  final String key;
  final String? value, placeholder, shortcutHint, tooltip;
  final bool liveChange, enabled, visible, autofocus;
  final UiCommand? onSubmit, onChange;
}

final class PasswordBoxUiNode extends UiV8ControlNode {
  const PasswordBoxUiNode({
    required this.key,
    required this.label,
    this.value,
    this.placeholder,
    this.sealed = false,
    this.revealable = true,
    this.helper,
    this.error,
    this.onSubmit,
    this.enabled = true,
    this.visible = true,
    this.tooltip,
  });

  final String key, label;
  final String? value, placeholder, helper, error, tooltip;
  final bool sealed, revealable, enabled, visible;
  final UiCommand? onSubmit;
}

final class PinInputUiNode extends UiV8ControlNode {
  const PinInputUiNode({
    required this.key,
    this.length = 6,
    this.value,
    this.helper,
    this.error,
    this.masked = false,
    this.onSubmit,
    this.enabled = true,
    this.visible = true,
  });

  final String key;
  final int length;
  final String? value, helper, error;
  final bool masked, enabled, visible;
  final UiCommand? onSubmit;
}

final class TextAreaUiNode extends UiV8ControlNode {
  const TextAreaUiNode({
    required this.key,
    required this.label,
    this.value,
    this.placeholder,
    this.maxLength,
    this.maxLines,
    this.helper,
    this.error,
    this.liveChange = false,
    this.onSubmit,
    this.enabled = true,
    this.visible = true,
  });

  final String key, label;
  final String? value, placeholder, helper, error;
  final int? maxLength, maxLines;
  final bool liveChange, enabled, visible;
  final UiCommand? onSubmit;
}

final class NumberBoxUiNode extends UiV8ControlNode {
  const NumberBoxUiNode({
    required this.key,
    this.label,
    required this.value,
    this.min,
    this.max,
    this.step = 1,
    this.unit,
    this.onChange,
    this.enabled = true,
    this.visible = true,
    this.tooltip,
  });

  final String key;
  final String? label, unit, tooltip;
  final num value, step;
  final num? min, max;
  final bool enabled, visible;
  final UiCommand? onChange;
}

final class TagInputUiNode extends UiV8ControlNode {
  const TagInputUiNode({
    required this.key,
    this.label,
    required this.tags,
    this.placeholder,
    this.onChange,
    this.enabled = true,
    this.visible = true,
  });

  final String key;
  final String? label, placeholder;
  final List<String> tags;
  final bool enabled, visible;
  final UiCommand? onChange;
}

final class FileDropZoneUiNode extends UiV8ControlNode {
  const FileDropZoneUiNode({
    required this.key,
    required this.prompt,
    this.acceptHint,
    this.browseLabel,
    this.onSelect,
    this.enabled = true,
    this.visible = true,
  });

  final String key, prompt;
  final String? acceptHint, browseLabel;
  final bool enabled, visible;
  final UiCommand? onSelect;
}

final class RadioGroupUiNode extends UiV8ControlNode {
  const RadioGroupUiNode({
    required this.key,
    this.label,
    this.selectedId,
    required this.options,
    this.horizontal = false,
    this.onSelect,
    this.enabled = true,
    this.visible = true,
  });

  final String key;
  final String? label, selectedId;
  final List<IcSelectOption> options;
  final bool horizontal, enabled, visible;
  final UiCommand? onSelect;
}

final class SegmentedControlUiNode extends UiV8ControlNode {
  const SegmentedControlUiNode({
    required this.key,
    this.selectedId,
    required this.options,
    this.onSelect,
    this.enabled = true,
    this.visible = true,
    this.size = IcControlSize.md,
  });

  final String key;
  final String? selectedId;
  final List<IcSelectOption> options;
  final bool enabled, visible;
  final IcControlSize size;
  final UiCommand? onSelect;
}

final class RangeSliderUiNode extends UiV8ControlNode {
  const RangeSliderUiNode({
    required this.key,
    this.label,
    required this.start,
    required this.end,
    required this.min,
    required this.max,
    this.step = 1,
    this.prefix,
    this.unit,
    this.onChange,
    this.enabled = true,
    this.visible = true,
  });

  final String key;
  final String? label, prefix, unit;
  final double start, end, min, max, step;
  final bool enabled, visible;
  final UiCommand? onChange;
}

final class DatePickerUiNode extends UiV8ControlNode {
  const DatePickerUiNode({
    required this.key,
    this.label,
    this.valueIso,
    this.presets,
    this.onSelect,
    this.enabled = true,
    this.visible = true,
  });

  final String key;
  final String? label, valueIso;
  final List<String>? presets;
  final bool enabled, visible;
  final UiCommand? onSelect;
}

final class TimePickerUiNode extends UiV8ControlNode {
  const TimePickerUiNode({
    required this.key,
    this.label,
    this.value,
    this.presets,
    this.onSelect,
    this.enabled = true,
    this.visible = true,
  });

  final String key;
  final String? label, value;
  final List<String>? presets;
  final bool enabled, visible;
  final UiCommand? onSelect;
}

final class ColorPickerUiNode extends UiV8ControlNode {
  const ColorPickerUiNode({
    required this.key,
    this.label,
    this.valueHex,
    this.swatches,
    this.opacityPercent = 100,
    this.onSelect,
    this.enabled = true,
    this.visible = true,
  });

  final String key;
  final String? label, valueHex;
  final List<String>? swatches;
  final int opacityPercent;
  final bool enabled, visible;
  final UiCommand? onSelect;
}

final class ChatComposerUiNode extends UiV8ControlNode {
  const ChatComposerUiNode({
    required this.key,
    this.value,
    this.placeholder,
    this.mode = IcChatComposerMode.idle,
    this.modelLabel,
    this.brandAsset,
    this.attachments = const [],
    this.voiceStatus,
    this.voiceError,
    this.voiceActive = false,
    this.onSubmit,
    this.onStop,
    this.onAttach,
    this.onRemoveAttachment,
    this.onSelectModel,
    this.onVoice,
    this.onDismissVoiceError,
    this.popoverContent,
    this.popoverOpen = false,
    this.onDismissPopover,
    this.onEditLast,
    this.maxWidth = 760,
    this.draftRevision = 0,
    this.enabled = true,
    this.visible = true,
  });

  final String key;
  final String? value,
      placeholder,
      modelLabel,
      brandAsset,
      voiceStatus,
      voiceError;
  final IcChatComposerMode mode;
  final List<String> attachments;
  final UiCommand? onSubmit,
      onStop,
      onAttach,
      onRemoveAttachment,
      onSelectModel,
      onVoice,
      onDismissVoiceError,
      onDismissPopover,
      onEditLast;
  final UiNode? popoverContent;
  final bool voiceActive, popoverOpen, enabled, visible;
  final double? maxWidth;
  final int draftRevision;
}

final class MemoryMeterUiNode extends UiV8ControlNode {
  const MemoryMeterUiNode({
    required this.key,
    required this.label,
    required this.usedGb,
    required this.totalGb,
    this.accent = 'primary',
    this.subtitle,
  });

  final String key, label, accent;
  final double usedGb, totalGb;
  final String? subtitle;
}

final class DownloadProgressRowUiNode extends UiV8ControlNode {
  const DownloadProgressRowUiNode({
    required this.key,
    required this.modelId,
    required this.displayName,
    required this.phase,
    this.bytesReceived = 0,
    this.totalBytes = 0,
    this.speedBytesPerSec = 0,
    this.etaSeconds,
    this.licenseBadge,
    this.sha256Verified = false,
    this.error,
    this.onInstall,
    this.onPause,
    this.onResume,
    this.onCancel,
  });

  final String key, modelId, displayName, phase;
  final int bytesReceived, totalBytes, speedBytesPerSec;
  final int? etaSeconds;
  final String? licenseBadge, error;
  final bool sha256Verified;
  final UiCommand? onInstall, onPause, onResume, onCancel;
}
