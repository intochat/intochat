import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

sealed class UiFeedbackChromeNode extends UiNode {
  const UiFeedbackChromeNode();
}

final class ProgressBarUiNode extends UiFeedbackChromeNode {
  const ProgressBarUiNode({
    required this.key,
    this.value,
    this.label,
    this.showLabel = true,
    this.tone = IcStatusTone.accent,
    this.height = 6,
    this.animate = true,
  });

  final String key;
  final double? value;
  final String? label;
  final bool showLabel, animate;
  final IcStatusTone tone;
  final double height;
}

final class ProgressRingUiNode extends UiFeedbackChromeNode {
  const ProgressRingUiNode({
    required this.key,
    this.size = 24,
    this.value,
    this.tone = IcStatusTone.accent,
    this.strokeWidth,
    this.animate = true,
  });

  final String key;
  final double size;
  final double? value, strokeWidth;
  final IcStatusTone tone;
  final bool animate;
}

final class ToastUiNode extends UiFeedbackChromeNode {
  const ToastUiNode({
    required this.key,
    required this.message,
    this.tone = IcStatusTone.done,
    this.actionLabel,
    this.onAction,
    this.onDismiss,
    this.progress,
  });

  final String key, message;
  final IcStatusTone tone;
  final String? actionLabel;
  final UiCommand? onAction, onDismiss;
  final double? progress;
}

final class SettingSectionUiNode extends UiFeedbackChromeNode {
  const SettingSectionUiNode({
    required this.key,
    required this.children,
    this.eyebrow,
    this.footer,
  });

  final String key;
  final List<UiNode> children;
  final String? eyebrow;
  final UiNode? footer;
}

final class ContentDialogUiNode extends UiFeedbackChromeNode {
  const ContentDialogUiNode({
    required this.key,
    required this.title,
    this.body,
    this.content,
    this.actions = const [],
    this.width = 360,
  });

  final String key, title;
  final String? body;
  final UiNode? content;
  final List<UiNode> actions;
  final double width;
}

final class InfoBadgeUiNode extends UiFeedbackChromeNode {
  const InfoBadgeUiNode({
    this.count,
    this.maxCount = 99,
    this.label,
    this.tone = IcStatusTone.accent,
  });

  final int? count;
  final int maxCount;
  final String? label;
  final IcStatusTone tone;
}

final class BrandAvatarUiNode extends UiFeedbackChromeNode {
  const BrandAvatarUiNode({this.monogram = 'IC|', this.size = 32});

  final String monogram;
  final double size;
}

final class HydrationBannerUiNode extends UiFeedbackChromeNode {
  const HydrationBannerUiNode({
    required this.key,
    required this.modelName,
    required this.progress,
    this.isReady = false,
    this.isVerifying = false,
    this.speedLabel,
    this.etaLabel,
    this.onInstantBridge,
    this.onImportOfflinePack,
    this.onDismiss,
  });

  final String key, modelName;
  final double progress;
  final bool isReady, isVerifying;
  final String? speedLabel, etaLabel;
  final UiCommand? onInstantBridge, onImportOfflinePack, onDismiss;
}

final class MenuAnchorUiNode extends UiFeedbackChromeNode {
  const MenuAnchorUiNode({
    required this.key,
    required this.trigger,
    required this.items,
    this.onSelect,
  });

  final String key;
  final UiNode trigger;
  final List<MenuItemUiModel> items;
  final UiCommand? onSelect;
}
