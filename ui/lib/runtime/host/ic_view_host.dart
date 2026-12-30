import 'dart:async';

import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_approval_card.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_code_block.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_markdown.dart';
import 'package:intochat_os_flutter_shell/controls/dataviz/ic_data_table.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_list_item.dart';
import 'package:intochat_os_flutter_shell/controls/media/ic_lottie.dart';
import 'package:intochat_os_flutter_shell/controls/layout/ic_master_detail.dart';
import 'package:intochat_os_flutter_shell/controls/layout/ic_panel.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_check_box.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_inline_save.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_select.dart';
import 'package:intochat_os_flutter_shell/controls/layout/ic_setting_row.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_slider.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_badge.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_status_pill.dart';
import 'package:intochat_os_flutter_shell/controls/feedback/ic_banner.dart';
import 'package:intochat_os_flutter_shell/controls/feedback/ic_empty_state.dart';
import 'package:intochat_os_flutter_shell/controls/navigation/ic_tabs.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_text_box.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_toggle.dart';
import 'package:intochat_os_flutter_shell/controls/overlays/ic_hover_hint.dart';
import 'package:intochat_os_flutter_shell/controls/media/ic_web_viewport.dart';
import 'package:intochat_os_flutter_shell/runtime/host/layout_view_host.dart';
import 'package:intochat_os_flutter_shell/runtime/host/control_view_host.dart';
import 'package:intochat_os_flutter_shell/runtime/host/shell_view_host.dart';
import 'package:intochat_os_flutter_shell/runtime/host/feedback_view_host.dart';
import 'package:intochat_os_flutter_shell/runtime/host/ic_child_neuron_host.dart';
import 'package:intochat_os_flutter_shell/runtime/host/screen_view_model.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

export 'package:intochat_os_flutter_shell/runtime/host/ic_child_neuron_host.dart';

typedef UiIntentHandler = void Function(UiIntent intent);

final class IcViewHost extends StatelessWidget {
  const IcViewHost({
    super.key,
    required this.node,
    required this.onDispatch,
    this.parentAppId,
    this.repository,
    this.onIntent,
    this.refreshEpoch = 0,
  });

  final UiNode node;
  final void Function(UiCommand command) onDispatch;
  final String? parentAppId;
  final ScreenRepository? repository;
  final UiIntentHandler? onIntent;
  final int refreshEpoch;

  void _triggerAction(UiCommand? command, UiIntent? intent) {
    if (command != null) {
      onDispatch(command);
    } else if (intent != null) {
      if (intent.kind.toLowerCase() == 'copy' && intent.arg != null) {
        unawaited(Clipboard.setData(ClipboardData(text: intent.arg!)));
      }
      onIntent?.call(intent);
    }
  }

  Widget _child(UiNode n) => IcViewHost(
    node: n,
    onDispatch: onDispatch,
    parentAppId: parentAppId,
    repository: repository,
    onIntent: onIntent,
    refreshEpoch: refreshEpoch,
  );

  static bool _isFullViewportNode(UiNode n) =>
      n is DockPanelUiNode ||
      n is StepFlowUiNode ||
      n is ScrollViewerUiNode ||
      n is SplitPaneUiNode ||
      n is MasterDetailUiNode ||
      n is NavigationViewUiNode ||
      n is ViewportUiNode;

  Widget _buildSettingControl(UiNode ctrl) => switch (ctrl) {
    ToggleUiNode t => IcToggle(
      semanticsId: t.key,
      label: t.label,
      value: t.isOn,
      help: t.help,
      enabled: t.enabled,
      showLabel: false,
      onChanged: t.onToggle != null ? (_) => onDispatch(t.onToggle!) : null,
    ),
    SelectUiNode s => IcSelect(
      semanticsId: s.key,
      label: s.label,
      selectedId: s.selectedId,
      options: s.options,
      enabled: s.enabled,
      showLabel: false,
      onChanged: s.onSelect != null
          ? (id) => onDispatch(s.onSelect!.withValue(id))
          : null,
    ),
    _ => _child(ctrl),
  };

  Widget _buildColumn(ColumnUiNode n) {
    final overlays = [
      for (final c in n.children)
        if (c is ModalOverlayUiNode || c is DrawerUiNode) c,
    ];
    final flowChildren = overlays.isEmpty
        ? n.children
        : [
            for (final c in n.children)
              if (c is! ModalOverlayUiNode && c is! DrawerUiNode) c,
          ];
    final crossAlign = switch (n.align?.toLowerCase()) {
      'center' => CrossAxisAlignment.center,
      'start' => CrossAxisAlignment.start,
      'end' => CrossAxisAlignment.end,
      _ => CrossAxisAlignment.stretch,
    };
    Widget col = Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: crossAlign,
      spacing: n.gap,
      children: [
        for (final c in (flowChildren.isEmpty ? overlays : flowChildren))
          _child(c),
      ],
    );
    if (n.maxWidth != null && n.maxWidth! > 0) {
      col = Center(
        child: ConstrainedBox(
          constraints: BoxConstraints(maxWidth: n.maxWidth!),
          child: col,
        ),
      );
    }
    return Padding(
      padding: EdgeInsets.all(n.padding),
      child: overlays.isEmpty || flowChildren.isEmpty
          ? col
          : Stack(
              children: [
                col,
                for (final o in overlays) Positioned.fill(child: _child(o)),
              ],
            ),
    );
  }

  @override
  Widget build(BuildContext context) =>
      _withFocusOrder(node.tabIndex, _buildInner(context));

  static Widget _withFocusOrder(int? tabIndex, Widget child) {
    if (tabIndex == null) return child;
    if (tabIndex < 0) return ExcludeFocusTraversal(child: child);
    return FocusTraversalOrder(
      order: NumericFocusOrder(tabIndex.toDouble()),
      child: child,
    );
  }

  Widget _buildInner(BuildContext context) {
    final current = node;
    if (current is UiV5LayoutNode) {
      return IcV5ViewHost.buildLayout(
        node: current,
        child: _child,
        onDispatch: onDispatch,
        onIntent: onIntent,
      );
    }
    if (current is UiV5AppNode) {
      return IcV5ViewHost.buildApp(
        node: current,
        child: _child,
        onDispatch: onDispatch,
        onTrigger: _triggerAction,
      );
    }
    if (current is UiShellChatNode) {
      return IcShellViewHost.build(
        node: current,
        child: _child,
        onDispatch: onDispatch,
      );
    }
    if (current is UiFeedbackChromeNode) {
      return IcFeedbackViewHost.build(
        context: context,
        node: current,
        child: _child,
        onDispatch: onDispatch,
      );
    }
    if (current is UiV8ControlNode) {
      return IcV8ViewHost.build(
        node: current,
        child: _child,
        onDispatch: onDispatch,
      );
    }
    if (current is UiV18Node) {
      return IcV8ViewHost.buildV18(
        node: current,
        child: _child,
        onDispatch: onDispatch,
      );
    }
    final t = IcTheme.of(context);
    return switch (current as UiCoreNode) {
      PanelUiNode n => IcPanel(
        key: n.key.isNotEmpty ? ValueKey(n.key) : null,
        title: n.title,
        subtitle: n.subtitle,
        surface: n.surface,
        padding: n.padding,
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          spacing: t.space.p10,
          children: [for (final c in n.children) _child(c)],
        ),
      ),
      SplitPaneUiNode n => IcSplitPane(
        ratio: n.ratio,
        leadingExtent: n.leadingExtent,
        gap: n.gap,
        shellFrame: n.shellFrame,
        leadingScrollable: !_isFullViewportNode(n.leading),
        trailingScrollable: !_isFullViewportNode(n.trailing),
        leading: _child(n.leading),
        trailing: _child(n.trailing),
      ),
      GridUiNode n => IcGrid(
        columns: n.columns,
        gap: n.gap,
        children: [for (final c in n.children) _child(c)],
      ),
      ColumnUiNode n => _buildColumn(n),
      RowUiNode n => Padding(
        padding: EdgeInsets.all(n.padding),
        child: n.extents != null && n.extents!.length == n.children.length
            ? Row(
                crossAxisAlignment: CrossAxisAlignment.center,
                spacing: n.gap,
                children: [
                  for (var i = 0; i < n.children.length; i++)
                    n.extents![i] > 0
                        ? Expanded(
                            flex: (n.extents![i] * 100).round().clamp(1, 1000),
                            child: _child(n.children[i]),
                          )
                        : _child(n.children[i]),
                ],
              )
            : n.justify != null
            ? Row(
                mainAxisAlignment: switch (n.justify!.toLowerCase()) {
                  'between' || 'spacebetween' => MainAxisAlignment.spaceBetween,
                  'center' => MainAxisAlignment.center,
                  'end' => MainAxisAlignment.end,
                  _ => MainAxisAlignment.start,
                },
                crossAxisAlignment: CrossAxisAlignment.center,
                spacing: n.gap,
                children: [for (final c in n.children) _child(c)],
              )
            : Wrap(
                spacing: n.gap,
                runSpacing: n.gap,
                crossAxisAlignment: WrapCrossAlignment.center,
                children: [for (final c in n.children) _child(c)],
              ),
      ),
      DividerUiNode n => IcDivider(label: n.label),
      TextBoxUiNode n =>
        !n.visible
            ? const SizedBox.shrink()
            : _withTooltip(
                n.tooltip,
                IcTextBox(
                  semanticsId: n.key,
                  label: n.label,
                  kind: n.kind,
                  value: n.value,
                  placeholder: n.placeholder,
                  helper: n.helper,
                  error: n.error,
                  enabled: n.enabled,
                  maxLength: n.maxLength,
                  shortcutHint: n.shortcutHint,
                  sealed: n.sealed,
                  autofocus: n.autofocus,
                  onChanged: n.onChange != null
                      ? (v) => onDispatch(n.onChange!.withValue(v))
                      : (n.liveChange && n.onSubmit != null
                            ? (v) => onDispatch(n.onSubmit!.withValue(v))
                            : null),
                  onSubmitted: n.onSubmit != null
                      ? (v) => onDispatch(n.onSubmit!.withValue(v))
                      : null,
                ),
              ),
      ButtonUiNode n =>
        !n.visible
            ? const SizedBox.shrink()
            : _withTooltip(
                n.tooltip,
                IcButton(
                  semanticsId: n.key,
                  label: n.label,
                  icon: n.icon,
                  tone: n.tone,
                  size: n.size,
                  loading: n.loading,
                  expand: n.expand,
                  onPressed: n.enabled
                      ? () => _triggerAction(n.command, n.intent)
                      : null,
                ),
              ),
      IconButtonUiNode n =>
        !n.visible
            ? const SizedBox.shrink()
            : IcIconButton(
                semanticsId: n.key,
                icon: n.icon,
                tooltip: n.tooltip,
                tone: n.tone,
                size: switch (n.size) {
                  IcControlSize.sm => t.densityTokens.controlHeightSm,
                  IcControlSize.md => t.densityTokens.controlHeightMd,
                  IcControlSize.lg => t.densityTokens.controlHeightLg,
                  null => null,
                },
                onPressed: n.enabled
                    ? () => _triggerAction(n.command, n.intent)
                    : null,
              ),
      ToggleUiNode n =>
        !n.visible
            ? const SizedBox.shrink()
            : _withTooltip(
                n.tooltip,
                IcToggle(
                  semanticsId: n.key,
                  label: n.label,
                  value: n.isOn,
                  help: n.help,
                  enabled: n.enabled,
                  onChanged: n.onToggle != null
                      ? (_) => onDispatch(n.onToggle!)
                      : null,
                ),
              ),
      CheckBoxUiNode n =>
        !n.visible
            ? const SizedBox.shrink()
            : _withTooltip(
                n.tooltip,
                IcCheckBox(
                  semanticsId: n.key,
                  label: n.label,
                  value: n.isOn,
                  indeterminate: n.indeterminate,
                  enabled: n.enabled,
                  onChanged: n.onToggle != null
                      ? (_) => onDispatch(n.onToggle!)
                      : null,
                ),
              ),
      SelectUiNode n =>
        !n.visible
            ? const SizedBox.shrink()
            : _withTooltip(
                n.tooltip,
                IcSelect(
                  semanticsId: n.key,
                  label: n.label,
                  selectedId: n.selectedId,
                  options: n.options,
                  enabled: n.enabled,
                  searchable: n.searchable,
                  showLabel: n.showLabel,
                  onChanged: n.onSelect != null
                      ? (id) => onDispatch(n.onSelect!.withValue(id))
                      : null,
                ),
              ),
      SliderUiNode n =>
        !n.visible
            ? const SizedBox.shrink()
            : _withTooltip(
                n.tooltip,
                IcSlider(
                  semanticsId: n.key,
                  label: n.label,
                  value: n.value,
                  min: n.min,
                  max: n.max,
                  step: n.step,
                  enabled: n.enabled,
                  onChanged: n.onChange != null
                      ? (v) => onDispatch(n.onChange!.withValue(v.toString()))
                      : null,
                ),
              ),
      TabsUiNode n => IcTabs(
        semanticsId: n.key,
        items: n.items,
        selectedId: n.selectedId,
        onSelect: (id) {
          if (n.onSelect != null) onDispatch(n.onSelect!.withValue(id));
        },
      ),
      DataTableUiNode n => IcDataTable(
        key: n.key.isNotEmpty ? ValueKey(n.key) : null,
        title: n.title,
        columns: n.columns,
        rows: n.rows,
        sortColumn: n.sortColumn == null
            ? null
            : (int.tryParse(n.sortColumn!) ??
                  (n.columns.contains(n.sortColumn!)
                      ? n.columns.indexOf(n.sortColumn!)
                      : null)),
        sortAscending: n.sortAscending,
        onSortColumn: n.onSortColumn != null
            ? (idx) => onDispatch(
                n.onSortColumn!.withValue(
                  idx < n.columns.length ? n.columns[idx] : '$idx',
                ),
              )
            : null,
        onSelectRow: n.select != null
            ? (idx) => onDispatch(n.select!.withValue('$idx'))
            : null,
      ),
      BadgeUiNode n => IcBadge(label: n.label, tone: n.tone, icon: n.icon),
      StatusPillUiNode n => IcStatusPill(
        label: n.label,
        tone: n.tone,
        icon: n.icon,
      ),
      HeadingUiNode n => Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.start,
        spacing: 2,
        children: [
          Text(
            n.value,
            style: switch (n.level) {
              1 => t.type.h1,
              3 => t.type.h3,
              _ => t.type.h2,
            },
          ),
          if (n.subtitle != null && n.subtitle!.isNotEmpty)
            Text(n.subtitle!, style: t.type.bodyMuted),
        ],
      ),
      TextUiNode n => Text(
        n.value,
        style:
            (n.role != null
                    ? t.type.forRole(n.role)
                    : n.mono
                    ? t.type.codeBlock
                    : n.tone == 'muted'
                    ? t.type.bodyMuted
                    : t.type.body)
                .copyWith(
                  fontSize: n.size,
                  fontFeatures: n.tabular
                      ? const [FontFeature.tabularFigures()]
                      : null,
                ),
      ),
      MarkdownUiNode n => IcMarkdown(text: n.value, editorial: n.editorial),
      CodeBlockUiNode n => IcCodeBlock(
        code: n.code,
        language: n.language,
        title: n.title,
        showLineNumbers: n.showLineNumbers,
        allowCopy: n.allowCopy,
        maxHeight: n.maxHeight,
        isDiff: n.isDiff,
      ),
      ApprovalCardUiNode n => IcApprovalCard(
        title: n.title,
        summary: n.summary,
        rows: n.rows,
        status: n.status,
        icon: n.icon,
        scopeLabel: n.capabilityLabel,
        approveLabel: n.approveLabel ?? 'Approve',
        rejectLabel: n.rejectLabel ?? 'Deny',
        onApprove: n.onApprove != null ? () => onDispatch(n.onApprove!) : null,
        onReject: n.onReject != null ? () => onDispatch(n.onReject!) : null,
      ),
      EmptyStateUiNode n => IcEmptyState(
        title: n.title,
        body: n.body,
        icon: n.icon,
        framed: n.framed,
        actions: [for (final s in n.suggestions) _child(s)],
        leading: n.lottieSource != null && n.lottieSource!.isNotEmpty
            ? IcLottie(
                asset: n.lottieSource!,
                width: 72,
                height: 72,
                fallbackIcon: 'sparkles',
              )
            : null,
      ),
      NeuronRefUiNode n => IcChildNeuronHost(
        parentAppId: parentAppId ?? '',
        neuronUri: n.neuronUri,
        repository: repository,
        parentDispatch: onDispatch,
        onIntent: onIntent,
        refreshEpoch: refreshEpoch,
      ),
      MasterDetailUiNode n => IcMasterDetail(
        masterWidth: n.masterWidth,
        searchKey: n.searchKey,
        searchValue: n.searchValue,
        searchPlaceholder: n.searchPlaceholder,
        onSearch: n.onSearch != null
            ? (v) => onDispatch(n.onSearch!.withValue(v))
            : null,
        master: [for (final c in n.master) _child(c)],
        detail: [for (final c in n.detail) _child(c)],
      ),
      ListItemUiNode n => IcListItem(
        semanticsId: n.key,
        title: n.title,
        subtitle: n.subtitle,
        icon: n.icon,
        brandAsset: n.brandAsset,
        trailingBadge: n.trailingBadge,
        trailingTone: n.trailingTone,
        selected: n.selected,
        compact: n.compact,
        caretIndicator: n.caretIndicator,
        trailingActionIcon: n.trailingActionIcon,
        trailingActionTooltip: n.trailingActionTooltip,
        onTrailingAction: n.onTrailingAction != null
            ? () => onDispatch(n.onTrailingAction!)
            : null,
        onPressed: (n.onSelect != null || n.intent != null)
            ? () => _triggerAction(n.onSelect, n.intent)
            : null,
      ),
      SettingRowUiNode n => IcSettingRow(
        title: n.title,
        description: n.description,
        icon: n.icon,
        showDivider: n.showDivider,
        control: _buildSettingControl(n.control),
      ),
      InlineSaveUiNode n =>
        !n.visible
            ? const SizedBox.shrink()
            : IcInlineSave(
                semanticsId: n.key,
                label: n.label,
                value: n.value,
                placeholder: n.placeholder,
                enabled: n.enabled,
                onSave: n.onSave != null
                    ? (v) => onDispatch(n.onSave!.withValue(v))
                    : null,
              ),
      BannerUiNode n => IcBanner(
        title: n.title,
        message: n.message,
        tone: n.tone,
        icon: n.icon,
        action: n.action != null ? _child(n.action!) : null,
        onDismiss: n.onDismiss != null ? () => onDispatch(n.onDismiss!) : null,
      ),
      LottieUiNode n => IcLottie(
        asset: n.source,
        width: n.width,
        height: n.height,
        loop: n.loop,
        autoplay: n.autoplay,
        speed: n.speed,
        markerName: n.stateMarker,
        loopMarkerName: n.loopMarker,
        adaptThemeColors: n.adaptThemeColors,
        colorPalette: IcLottie.parseColorPalette(n.colorPalette),
        fallbackIcon: n.fallbackIcon ?? 'sparkles',
        semanticsLabel: n.semanticsLabel,
      ),
      ViewportUiNode n => IcWebViewport(
        key: n.key.isNotEmpty ? ValueKey(n.key) : null,
        title: n.studioId,
        url: n.embedUrl.isNotEmpty ? n.embedUrl : n.documentPath,
        onPopOut: n.allowPopOut
            ? () =>
                  onIntent?.call(UiIntent(kind: 'openWindow', arg: n.studioId))
            : null,
      ),
    };
  }

  static Widget _withTooltip(String? tip, Widget child) =>
      tip != null && tip.isNotEmpty
      ? IcHoverHint(message: tip, child: child)
      : child;
}
