import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

typedef UiNodeBuilder = Widget Function(UiNode node);
typedef UiActionTrigger = void Function(UiCommand? command, UiIntent? intent);

abstract final class IcV5ViewHost {
  static Widget buildLayout({
    required UiV5LayoutNode node,
    required UiNodeBuilder child,
    required void Function(UiCommand command) onDispatch,
    void Function(UiIntent intent)? onIntent,
  }) => switch (node) {
    NavigationViewUiNode n => IcNavigationView(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      items: n.items,
      sidebarWidth: n.sidebarWidth,
      searchKey: n.searchKey,
      searchValue: n.searchValue,
      searchPlaceholder: n.searchPlaceholder,
      onSearch: n.onSearch != null
          ? (v) => onDispatch(n.onSearch!.withValue(v))
          : null,
      onSelectItem: (item) {
        if (item.onSelect case final UiCommand cmd) {
          onDispatch(cmd);
        } else if (n.onSelect != null) {
          onDispatch(n.onSelect!.withValue(item.id));
        }
      },
      contentIsFullViewport:
          n.contentFullViewport ||
          n.content is ScrollViewerUiNode ||
          n.content is DockPanelUiNode ||
          n.content is MasterDetailUiNode ||
          n.content is SplitPaneUiNode ||
          n.content is ViewportUiNode,
      compact: n.compact,
      showCaret: n.showCaret,
      content: child(n.content),
    ),
    DockPanelUiNode n => IcDockPanel(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      center: child(n.center),
      top: n.top != null ? child(n.top!) : null,
      bottom: n.bottom != null ? child(n.bottom!) : null,
      left: n.left != null ? child(n.left!) : null,
      right: n.right != null ? child(n.right!) : null,
      gap: n.gap,
    ),
    ModalOverlayUiNode n => IcModalOverlay(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      title: n.title,
      width: n.width,
      secureCaptureGuard: n.secureCaptureGuard,
      onClose: n.onClose != null ? () => onDispatch(n.onClose!) : null,
      content: child(n.content),
    ),
    DrawerUiNode n => IcDrawer(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      title: n.title,
      subtitle: n.subtitle,
      width: n.width,
      onClose: n.onClose != null ? () => onDispatch(n.onClose!) : null,
      content: child(n.content),
    ),
    PopoverUiNode n => IcPopover(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      anchor: child(n.anchor),
      content: child(n.content),
      title: n.title,
      open: n.open,
      placement: n.placement,
      onDismiss: n.onDismiss != null ? () => onDispatch(n.onDismiss!) : null,
    ),
    ScrollViewerUiNode n => IcScrollViewer(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      maxContentWidth: n.maxContentWidth,
      padding: n.padding,
      child: child(n.child),
    ),
    ExpanderUiNode n => IcExpander(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      title: n.title,
      subtitle: n.subtitle,
      icon: n.icon,
      expanded: n.expanded,
      trailing: n.trailing != null ? child(n.trailing!) : null,
      onToggle: n.onToggle != null ? () => onDispatch(n.onToggle!) : null,
      content: child(n.content),
    ),
    CommandBarUiNode n => IcCommandBar(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      primary: [for (final p in n.primary) child(p)],
      secondary: [for (final s in n.secondary) child(s)],
    ),
    BreadcrumbBarUiNode n => IcBreadcrumbBar(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      segments: n.segments,
      onSelect: n.onSelect != null
          ? (id) => onDispatch(n.onSelect!.withValue(id))
          : null,
    ),
    StatusBarUiNode n => IcStatusBar(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      leading: [for (final l in n.leading) child(l)],
      trailing: [for (final r in n.trailing) child(r)],
      framed: n.framed,
    ),
    StepFlowUiNode n => IcStepFlow(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      currentStep: n.currentStep,
      totalSteps: n.totalSteps,
      brandLabel: n.brandLabel,
      brandMonogram: n.brandMonogram,
      stepLabel: n.stepLabel,
      footerNote: n.footerNote,
      maxContentWidth: n.maxContentWidth,
      topAction: n.topAction != null ? child(n.topAction!) : null,
      backAction: n.backAction != null ? child(n.backAction!) : null,
      nextAction: n.nextAction != null ? child(n.nextAction!) : null,
      content: child(n.content),
    ),
    MascotStageUiNode n => IcMascotStage(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      activeMascotId: n.activeMascotId,
      lottieAsset: n.lottieAsset,
      stateMarker: n.stateMarker,
      caption: n.caption,
      haloSize: n.haloSize,
      totalItems: n.totalItems,
      activeIndex: n.activeIndex,
      prevLottieAsset: n.prevLottieAsset,
      nextLottieAsset: n.nextLottieAsset,
      onPrev: n.onPrev != null ? () => onDispatch(n.onPrev!) : null,
      onNext: n.onNext != null ? () => onDispatch(n.onNext!) : null,
      orbitalNodes: n.orbitalNodes,
      onSelectOrbitalNode: n.orbitalCommands.isNotEmpty
          ? (k) {
              final cmd = n.orbitalCommands[k];
              if (cmd != null) onDispatch(cmd);
            }
          : null,
      dockedExternally: n.dockedExternally,
      dockedCaption: n.dockedCaption,
      adaptThemeColors: n.adaptThemeColors,
      colorPalette: n.colorPalette,
    ),
    CommandPaletteUiNode n => IcCommandPalette(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      title: n.title,
      query: n.query,
      entries: [
        for (final item in n.items)
          if (item is ListItemUiNode)
            IcCommandPaletteEntry.item(
              semanticsId: item.key,
              title: item.title,
              subtitle: item.subtitle,
              icon: item.icon,
              brandAsset: item.brandAsset,
              trailingBadge: item.trailingBadge,
              trailingTone: item.trailingTone,
              compact: item.compact,
              caretIndicator: item.caretIndicator,
              onExecute: () {
                if (item.onSelect != null) {
                  onDispatch(item.onSelect!);
                } else if (item.intent != null) {
                  onIntent?.call(item.intent!);
                }
              },
            )
          else
            IcCommandPaletteEntry.custom(child(item)),
      ],
      placeholder: n.placeholder,
      shortcutHint: n.shortcutHint,
      brandAsset: n.brandAsset,
      onQueryChanged: n.onQueryChanged != null
          ? (v) => onDispatch(n.onQueryChanged!.withValue(v))
          : null,
      onExecuteQuery: n.onExecute != null
          ? (v) => onDispatch(n.onExecute!.withValue(v))
          : null,
      onDismiss: () => onIntent?.call(
        const UiIntent(kind: 'openWindow', arg: 'console:close'),
      ),
      autoFocus: n.autoFocus,
    ),
  };

  static Widget buildApp({
    required UiV5AppNode node,
    required UiNodeBuilder child,
    required void Function(UiCommand command) onDispatch,
    required UiActionTrigger onTrigger,
  }) => switch (node) {
    BrandIconUiNode n => IcBrandIcon(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      assetId: n.assetId,
      size: n.size,
      isAppTile: n.isAppTile,
    ),
    KeyCapUiNode n => IcKeyCap(label: n.label, keys: n.keys, flat: n.flat),
    HyperlinkPillUiNode n => IcHyperlinkPill(
      semanticsId: n.key,
      label: n.label,
      appIcon: n.appIcon,
      brandAsset: n.brandAsset,
      inlineLink: n.inlineLink,
      onPressed: () => onTrigger(n.command, n.intent),
    ),
    TaskProgressCardUiNode n => IcTaskProgressCard(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      title: n.title,
      steps: n.steps,
      collapsible: n.collapsible,
    ),
    ChartCardUiNode n => IcChartCard(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      title: n.title,
      chartKind: n.chartKind,
      series: n.series,
      action: n.action != null ? child(n.action!) : null,
    ),
    MarkdrawCardUiNode n => IcMarkdrawCard(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      diagramId: n.diagramId,
      revision: n.revision,
      svgMarkup: n.svgMarkup,
      openAction: n.openAction != null ? child(n.openAction!) : null,
    ),
    VoiceClipCardUiNode n => IcVoiceClipCard(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      durationLabel: n.durationLabel,
      transcriptExcerpt: n.transcriptExcerpt,
      progress: n.progress,
      waveform: n.waveform,
      onPlay: n.onPlay != null ? () => onDispatch(n.onPlay!) : null,
    ),
    ColoredTabStripUiNode n => IcColoredTabStrip(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      tabs: n.tabs,
      onSelect: (id) => onDispatch(n.onSelect.withValue(id)),
      onRename: n.onRename != null
          ? (v) => onDispatch(n.onRename!.withValue(v))
          : null,
      onClose: n.onClose != null
          ? (id) => onDispatch(n.onClose!.withValue(id))
          : null,
      onAdd: n.onAdd != null ? () => onDispatch(n.onAdd!) : null,
    ),
    MediaGridUiNode n => IcMediaGrid(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      items: n.items,
      columns: n.columns,
      onSelect: (item) {
        if (item.onSelect case final UiCommand cmd) onDispatch(cmd);
      },
    ),
    CallDockUiNode n => IcCallDock(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      actions: n.actions,
      onAction: (action) => onTrigger(
        action.command is UiCommand ? action.command as UiCommand : null,
        action.intent is UiIntent ? action.intent as UiIntent : null,
      ),
    ),
    GraphCanvasUiNode n => IcGraphCanvas(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      queryText: n.queryText,
      nodes: n.nodes,
      edges: n.edges,
    ),
    FilterChipBarUiNode n => IcFilterChipBar(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      chips: n.chips,
      onToggle: (id) => onDispatch(n.onToggle.withValue(id)),
      onClearAll: n.onClearAll != null ? () => onDispatch(n.onClearAll!) : null,
    ),
    TreeViewUiNode n => IcTreeView(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      items: n.items,
      selectedId: n.selectedId,
      framed: n.framed,
      onSelect: n.onSelect != null
          ? (id) => onDispatch(n.onSelect!.withValue(id))
          : null,
    ),
    PropertyGridUiNode n => IcPropertyGrid(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      title: n.title,
      entries: n.entries,
    ),
    MetricCardUiNode n => IcMetricCard(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      label: n.label,
      value: n.value,
      delta: n.delta,
      deltaTone: n.deltaTone,
      icon: n.icon,
    ),
    FileEntryRowUiNode n => IcFileEntryRow(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      name: n.name,
      isFolder: n.isFolder,
      iconAsset: n.iconAsset,
      isAppTile: n.isAppTile,
      sourceBadge: n.sourceBadge,
      sizeLabel: n.sizeLabel,
      modifiedLabel: n.modifiedLabel,
      actionLabel: n.actionLabel,
      selected: n.selected,
      onSelect: n.onSelect != null ? () => onDispatch(n.onSelect!) : null,
      onAction: (n.onAction != null || n.actionIntent != null)
          ? () => onTrigger(n.onAction, n.actionIntent)
          : null,
      onMenu: n.onMenu != null ? () => onDispatch(n.onMenu!) : null,
    ),
    FileGridCardUiNode n => IcFileGridCard(
      key: n.key.isNotEmpty ? ValueKey(n.key) : null,
      name: n.name,
      isFolder: n.isFolder,
      iconAsset: n.iconAsset,
      isAppTile: n.isAppTile,
      sourceBadge: n.sourceBadge,
      metaLabel: n.metaLabel,
      selected: n.selected,
      onSelect: n.onSelect != null ? () => onDispatch(n.onSelect!) : null,
      onMenu: n.onMenu != null ? () => onDispatch(n.onMenu!) : null,
    ),
  };
}
