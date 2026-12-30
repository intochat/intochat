import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

export 'package:intochat_os_flutter_shell/controls/display/ic_mascot_stage.dart'
    show MascotOrbitalNodeModel;
export 'package:intochat_os_flutter_shell/controls/models/ui_models.dart';

sealed class UiV5LayoutNode extends UiNode {
  const UiV5LayoutNode({super.tabIndex});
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
    this.contentFullViewport = false,
    this.compact = false,
    this.showCaret = true,
  });

  final String key;
  final List<NavItemUiModel> items;
  final UiNode content;
  final double sidebarWidth;
  final String? searchKey, searchValue, searchPlaceholder;
  final UiCommand? onSearch, onSelect;
  final bool contentFullViewport, compact, showCaret;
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
    this.subtitle,
  });

  final String key, title;
  final String? subtitle;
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
    this.placement = 'below',
    this.title,
  });

  final String key, placement;
  final String? title;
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
    this.stickToBottom = false,
  });

  final String key;
  final UiNode child;
  final double? maxContentWidth;
  final double padding;
  final bool stickToBottom;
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
    this.trailing,
  });

  final String key, title;
  final UiNode content;
  final UiNode? trailing;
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
    this.framed = false,
  });

  final String key;
  final List<UiNode> leading, trailing;
  final bool framed;
}

final class StepFlowUiNode extends UiV5LayoutNode {
  const StepFlowUiNode({
    required this.key,
    required this.currentStep,
    required this.totalSteps,
    required this.content,
    this.brandLabel = 'IntoChat',
    this.brandMonogram = 'IC|',
    this.stepLabel,
    this.footerNote,
    this.maxContentWidth = 820,
    this.topAction,
    this.backAction,
    this.nextAction,
  });

  final String key, brandLabel, brandMonogram;
  final int currentStep, totalSteps;
  final UiNode content;
  final String? stepLabel, footerNote;
  final double maxContentWidth;
  final UiNode? topAction, backAction, nextAction;
}

final class MascotStageUiNode extends UiV5LayoutNode {
  const MascotStageUiNode({
    required this.key,
    required this.activeMascotId,
    required this.lottieAsset,
    this.stateMarker = 'idle',
    this.caption,
    this.haloSize = 156,
    this.totalItems = 10,
    this.activeIndex = 0,
    this.prevLottieAsset,
    this.nextLottieAsset,
    this.onPrev,
    this.onNext,
    this.orbitalNodes = const [],
    this.orbitalCommands = const {},
    this.dockedExternally = false,
    this.dockedCaption,
    this.adaptThemeColors = false,
    this.colorPalette,
  });

  final String key, activeMascotId, lottieAsset;
  final String? stateMarker,
      caption,
      prevLottieAsset,
      nextLottieAsset,
      dockedCaption;
  final double haloSize;
  final int totalItems, activeIndex;
  final UiCommand? onPrev, onNext;
  final List<MascotOrbitalNodeModel> orbitalNodes;
  final Map<String, UiCommand> orbitalCommands;
  final bool dockedExternally;
  final bool adaptThemeColors;
  final Map<String, String>? colorPalette;
}

final class CommandPaletteUiNode extends UiV5LayoutNode {
  const CommandPaletteUiNode({
    required this.key,
    required this.title,
    required this.query,
    required this.items,
    this.placeholder = 'Search apps, settings, or ask Assistant...',
    this.shortcutHint,
    this.brandAsset,
    this.onQueryChanged,
    this.onExecute,
    this.autoFocus = true,
    super.tabIndex,
  });

  final String key, title, query, placeholder;
  final String? shortcutHint, brandAsset;
  final List<UiNode> items;
  final UiCommand? onQueryChanged, onExecute;
  final bool autoFocus;
}
