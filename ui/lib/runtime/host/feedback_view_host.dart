import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/runtime/host/layout_view_host.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

abstract final class IcFeedbackViewHost {
  static Widget build({
    required BuildContext context,
    required UiFeedbackChromeNode node,
    required UiNodeBuilder child,
    required void Function(UiCommand command) onDispatch,
  }) => switch (node) {
    ProgressBarUiNode n => IcProgressBar(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      value: n.value,
      label: n.label,
      showLabel: n.showLabel,
      tone: n.tone,
      height: n.height,
      animate: n.animate,
    ),
    ProgressRingUiNode n => IcProgressRing(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      size: n.size,
      value: n.value,
      color: IcTheme.of(context).colors.toneColors(n.tone).$2,
      strokeWidth: n.strokeWidth,
      animate: n.animate,
    ),
    ToastUiNode n => IcToast(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      message: n.message,
      tone: n.tone,
      actionLabel: n.actionLabel,
      onAction: n.onAction != null ? () => onDispatch(n.onAction!) : null,
      onDismiss: n.onDismiss != null ? () => onDispatch(n.onDismiss!) : null,
      progress: n.progress,
    ),
    SettingSectionUiNode n => IcSettingSection(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      eyebrow: n.eyebrow,
      footer: n.footer != null ? child(n.footer!) : null,
      children: [for (final c in n.children) child(c)],
    ),
    ContentDialogUiNode n => IcContentDialog(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      title: n.title,
      body: n.body,
      content: n.content != null ? child(n.content!) : null,
      actions: [for (final a in n.actions) child(a)],
      width: n.width,
    ),
    InfoBadgeUiNode n => IcInfoBadge(
      count: n.count,
      maxCount: n.maxCount,
      label: n.label,
      tone: n.tone,
    ),
    BrandAvatarUiNode n => IcBrandAvatar(monogram: n.monogram, size: n.size),
    HydrationBannerUiNode n => IcHydrationBanner(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      modelName: n.modelName,
      progress: n.progress,
      isReady: n.isReady,
      isVerifying: n.isVerifying,
      speedLabel: n.speedLabel,
      etaLabel: n.etaLabel,
      onInstantBridge: n.onInstantBridge != null
          ? () => onDispatch(n.onInstantBridge!)
          : null,
      onImportOfflinePack: n.onImportOfflinePack != null
          ? () => onDispatch(n.onImportOfflinePack!)
          : null,
      onDismiss: n.onDismiss != null ? () => onDispatch(n.onDismiss!) : null,
    ),
    MenuAnchorUiNode n => IcMenuAnchor(
      items: _toMenuItems(n.items, onDispatch),
      onSelected: (item) {
        if (n.onSelect != null) {
          onDispatch(n.onSelect!.withValue(item.id));
        }
      },
      builder: (_, _, toggle) => GestureDetector(
        onTap: toggle,
        child: child(n.trigger),
      ),
    ),
  };

  static List<IcMenuItem> _toMenuItems(
    List<MenuItemUiModel> items,
    void Function(UiCommand command) onDispatch,
  ) => [
    for (final it in items)
      IcMenuItem(
        id: it.id,
        label: it.label,
        icon: it.icon,
        shortcut: it.shortcut,
        danger: it.danger,
        dividerBefore: it.dividerBefore,
        disabled: it.disabled,
        submenu: _toMenuItems(it.submenu, onDispatch),
        onSelected: it.command != null ? () => onDispatch(it.command!) : null,
      ),
  ];
}
