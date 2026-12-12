import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../components/workspace/ui_workspace_components.dart';
import '../../primitives/surfaces/resizable_sash.dart';
import 'split_pane_node.dart' show kCompactSplitPaneBreakpoint;
import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../../wire/wire.dart';
import '../node_context.dart';
import '../core/node_renderer.dart';
import '../core/window_status_scope.dart';

const String _settingsShellKey = 'settings-shell';

const double kShellSidebarDefaultWidth = 256;
const double kShellSidebarMinWidth = 220;
const double kShellSidebarMaxWidth = 360;

const double kShellInspectorDefaultWidth = 320;
const double kShellInspectorMinWidth = 260;
const double kShellInspectorMaxWidth = 640;

/// Studio-grade desktop application shell (`AppShellNode`):
/// - Flush, compact `42px`–`48px` top toolbar header with 1-click sidebar and
///   inspector collapse/expand buttons (`key:shell-toggle-sidebar`,
///   `key:shell-toggle-inspector`).
/// - Draggable & keyboard-adjustable resize sashes on `sidebar` (`180–360px`,
///   default `248px`) and `inspector` (`260–640px`, default `320px`).
/// - Smooth `180ms` animated body transitions (`fade-through`, `shared-axis-x`,
///   `shared-axis-z`, `camera-fly-to`) respecting reduced-motion preferences.
/// - Clean vertical stack fallback on compact viewports (`< 640px`).
Widget renderAppShell(AppShellNode node, NodeContext ctx) => Semantics(
  container: true,
  explicitChildNodes: true,
  label: controlNameOf(node.automationName, node.key, node.key),
  child: AppShellView(node: node, ctx: ctx),
);

/// Responsive desktop application shell view for [AppShellNode].
class AppShellView extends StatefulWidget {
  const AppShellView({super.key, required this.node, required this.ctx});

  final AppShellNode node;
  final NodeContext ctx;

  @override
  State<AppShellView> createState() => _AppShellViewState();
}

class _AppShellViewState extends State<AppShellView> {
  double _sidebarWidth = kShellSidebarDefaultWidth;
  double _inspectorWidth = kShellInspectorDefaultWidth;
  bool _sidebarCollapsed = false;
  bool _inspectorCollapsed = false;
  WindowStatusScope? _windowScope;

  // Settings on a phone is an index → detail stack, not a squeezed two-pane.
  String? _settingsPageKey;
  bool _settingsShowBody = false;

  @override
  void didUpdateWidget(covariant AppShellView oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (widget.node.key != _settingsShellKey) return;
    final next = _firstSettingsPageKey(widget.node.body);
    if (_settingsPageKey != null && next != _settingsPageKey) {
      _settingsPageKey = next;
      _settingsShowBody = true;
    } else {
      _settingsPageKey ??= next;
    }
  }

  static String? _firstSettingsPageKey(Node? node) {
    if (node == null) return null;
    if (node is SettingsPageNode) return node.key;
    if (node is ColumnNode) {
      for (final child in node.children) {
        final key = _firstSettingsPageKey(child);
        if (key != null) return key;
      }
    }
    if (node is RowNode) {
      for (final child in node.children) {
        final key = _firstSettingsPageKey(child);
        if (key != null) return key;
      }
    }
    return null;
  }

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    _windowScope = WindowStatusScope.maybeOf(context);
  }

  @override
  void dispose() {
    final scope = _windowScope;
    if (scope != null) {
      WidgetsBinding.instance.addPostFrameCallback(
        (_) => scope.onStatus(WindowAppStatus.none),
      );
    }
    super.dispose();
  }

  // The hosting window draws the status dot and the "Open in browser" item.
  void _reportWindowStatus() {
    final scope = _windowScope;
    if (scope == null) return;
    final status = WindowAppStatus(
      status: widget.node.windowStatus,
      label: widget.node.windowStatusLabel,
      externalUrl: widget.node.externalUrl,
    );
    WidgetsBinding.instance.addPostFrameCallback((_) => scope.onStatus(status));
  }

  Widget _buildPaneToggle({
    required UiColors c,
    required String identifier,
    required String buttonKey,
    required IconData icon,
    required bool expanded,
    required String expandLabel,
    required String collapseLabel,
    required bool enabled,
    required VoidCallback onToggle,
  }) {
    final label = expanded ? collapseLabel : expandLabel;
    return Semantics(
      key: ValueKey(buttonKey),
      identifier: identifier,
      button: true,
      enabled: enabled,
      toggled: expanded,
      label: label,
      onTap: enabled ? onToggle : null,
      child: ExcludeSemantics(
        child: Tooltip(
          message: label,
          child: Material(
            color: Colors.transparent,
            child: InkWell(
              borderRadius: BorderRadius.circular(UiTokens.of(context).xs),
              onTap: enabled ? onToggle : null,
              child: Container(
                width: 28,
                height: 28,
                decoration: BoxDecoration(
                  color: expanded ? c.accentTint : Colors.transparent,
                  borderRadius: BorderRadius.circular(UiTokens.of(context).xs),
                  border: Border.all(
                    color: expanded
                        ? c.accent.withValues(alpha: 0.35)
                        : c.borderHairline,
                  ),
                ),
                child: Center(
                  child: Icon(
                    icon,
                    size: 14,
                    color: expanded ? c.accent : c.textMuted,
                  ),
                ),
              ),
            ),
          ),
        ),
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final node = widget.node;
    final ctx = widget.ctx;
    final inner = ctx.deeper();
    _reportWindowStatus();

    return LayoutBuilder(
      builder: (context, constraints) {
        final boundedHeight =
            constraints.hasBoundedHeight && constraints.maxHeight.isFinite;
        final boundedWidth =
            constraints.hasBoundedWidth && constraints.maxWidth.isFinite;
        final bodyWidget = NodeRenderer.render(node.body, inner);
        final bodyFills = NodeRenderer.fills(node.body);

        final compact =
            boundedWidth && constraints.maxWidth < kCompactSplitPaneBreakpoint;

        if (compact && node.key == _settingsShellKey && node.sidebar != null) {
          if (!_settingsShowBody) {
            final index = Container(
              padding: const EdgeInsets.all(8),
              decoration: BoxDecoration(
                color: c.surfaceSunk,
                borderRadius: BorderRadius.circular(UiTokens.of(context).card),
                border: Border.all(color: c.borderHairline),
              ),
              child: NodeRenderer.render(node.sidebar!, inner),
            );
            return Padding(
              padding: const EdgeInsets.fromLTRB(8, 6, 8, 10),
              child: boundedHeight
                  ? SingleChildScrollView(primary: false, child: index)
                  : index,
            );
          }
          final detail = Padding(
            padding: const EdgeInsets.fromLTRB(8, 0, 8, 10),
            child: bodyWidget,
          );
          return Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Padding(
                padding: const EdgeInsets.fromLTRB(4, 4, 8, 0),
                child: Row(
                  children: [
                    IconButton(
                      tooltip: 'All settings',
                      onPressed: () =>
                          setState(() => _settingsShowBody = false),
                      icon: const Icon(LucideIcons.chevronLeft, size: 18),
                    ),
                    Text(
                      'Settings',
                      style: UiType.textStyle(
                        15,
                        weight: FontWeight.w600,
                        color: c.textStrong,
                      ),
                    ),
                  ],
                ),
              ),
              if (boundedHeight)
                Expanded(
                  child: SingleChildScrollView(primary: false, child: detail),
                )
              else
                detail,
            ],
          );
        }

        if (compact) {
          final stacked = Padding(
            padding: const EdgeInsets.fromLTRB(8, 6, 8, 10),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              spacing: 8,
              children: [
                if (node.toolbar case final toolbar?)
                  NodeRenderer.render(toolbar, inner),
                if (node.sidebar case final sidebar?)
                  Container(
                    padding: const EdgeInsets.all(8),
                    decoration: BoxDecoration(
                      color: c.surfaceSunk,
                      borderRadius: BorderRadius.circular(
                        UiTokens.of(context).card,
                      ),
                      border: Border.all(color: c.borderHairline),
                    ),
                    child: NodeRenderer.render(sidebar, inner),
                  ),
                bodyWidget,
                if (node.inspector case final inspector?)
                  Container(
                    padding: const EdgeInsets.all(8),
                    decoration: BoxDecoration(
                      color: c.surfaceSunk,
                      borderRadius: BorderRadius.circular(
                        UiTokens.of(context).card,
                      ),
                      border: Border.all(color: c.borderHairline),
                    ),
                    child: NodeRenderer.render(inspector, inner),
                  ),
              ],
            ),
          );
          return boundedHeight
              ? SingleChildScrollView(primary: false, child: stacked)
              : stacked;
        }

        Widget scrollPane(
          Node paneNode,
          Widget rendered, {
          EdgeInsets? padding,
        }) {
          if (!boundedHeight || NodeRenderer.fills(paneNode)) {
            return rendered;
          }
          return SingleChildScrollView(
            primary: false,
            padding: padding ?? const EdgeInsets.only(bottom: 10),
            child: rendered,
          );
        }

        final transition = parseViewTransition(node.transition);
        final bodySignature = shellBodyTransitionSignature(
          node.body,
          node.transition,
        );

        final Widget rawMain = boundedHeight
            ? (bodyFills
                  ? bodyWidget
                  : SingleChildScrollView(
                      primary: false,
                      padding: const EdgeInsets.only(bottom: 10),
                      child: bodyWidget,
                    ))
            : bodyWidget;

        final Widget mainArea = UiViewTransition(
          transition: transition,
          signature: bodySignature,
          child: rawMain,
        );

        final hasSidebar = node.sidebar != null;
        final hasInspector = node.inspector != null;
        final showSidebar = hasSidebar && !_sidebarCollapsed;
        final showInspector = hasInspector && !_inspectorCollapsed;

        // Compute clamped side rail widths so body always retains healthy space.
        final contentAvailWidth = boundedWidth
            ? math.max(0.0, constraints.maxWidth - 16.0)
            : 1440.0;
        final minBodyReserve = math.min(220.0, contentAvailWidth * 0.32);
        var maxSideBudget = math.max(
          0.0,
          contentAvailWidth -
              minBodyReserve -
              (showSidebar && node.sidebarResizable
                  ? kResizableSashHitWidth
                  : 0.0) -
              (showInspector ? kResizableSashHitWidth : 0.0),
        );

        double effectiveSidebar = 0;
        if (showSidebar) {
          final rawSide = _sidebarWidth.clamp(
            kShellSidebarMinWidth,
            kShellSidebarMaxWidth,
          );
          final cap = showInspector ? maxSideBudget * 0.46 : maxSideBudget;
          effectiveSidebar = cap >= kShellSidebarMinWidth
              ? rawSide.clamp(kShellSidebarMinWidth, cap)
              : math.max(0.0, cap);
          maxSideBudget = math.max(0.0, maxSideBudget - effectiveSidebar);
        }

        double effectiveInspector = 0;
        if (showInspector) {
          final rawInsp = _inspectorWidth.clamp(
            kShellInspectorMinWidth,
            kShellInspectorMaxWidth,
          );
          effectiveInspector = maxSideBudget >= kShellInspectorMinWidth
              ? rawInsp.clamp(
                  kShellInspectorMinWidth,
                  math.min(kShellInspectorMaxWidth, maxSideBudget),
                )
              : math.max(0.0, maxSideBudget);
        }

        final sidebarToggle = hasSidebar && node.paneToggles
            ? _buildPaneToggle(
                c: c,
                identifier: 'key:shell-toggle-sidebar',
                buttonKey: 'shell-toggle-sidebar',
                icon: LucideIcons.panelLeft,
                expanded: !_sidebarCollapsed,
                expandLabel: 'Expand sidebar',
                collapseLabel: 'Collapse sidebar',
                enabled: ctx.enabled,
                onToggle: () =>
                    setState(() => _sidebarCollapsed = !_sidebarCollapsed),
              )
            : null;

        final inspectorToggle = hasInspector && node.paneToggles
            ? _buildPaneToggle(
                c: c,
                identifier: 'key:shell-toggle-inspector',
                buttonKey: 'shell-toggle-inspector',
                icon: LucideIcons.panelRight,
                expanded: !_inspectorCollapsed,
                expandLabel: 'Expand inspector',
                collapseLabel: 'Collapse inspector',
                enabled: ctx.enabled,
                onToggle: () =>
                    setState(() => _inspectorCollapsed = !_inspectorCollapsed),
              )
            : null;

        final hasSideRails = showSidebar || showInspector;
        final isEdgeToEdge =
            node.edgeToEdge ||
            hasSideRails ||
            (node.body is WebBrowserNode &&
                node.sidebar == null &&
                node.inspector == null);

        final Widget paddedMainArea = hasSideRails && !node.edgeToEdge
            ? Padding(
                padding: const EdgeInsets.fromLTRB(12, 8, 12, 10),
                child: mainArea,
              )
            : mainArea;

        final panesRow = Row(
          crossAxisAlignment: boundedHeight
              ? CrossAxisAlignment.stretch
              : CrossAxisAlignment.start,
          children: [
            if (showSidebar) ...[
              Container(
                key: const ValueKey('shell-sidebar-pane'),
                width: effectiveSidebar,
                padding: const EdgeInsets.fromLTRB(8, 10, 8, 10),
                decoration: BoxDecoration(
                  color: c.surfaceSunk,
                  border: Border(
                    right: BorderSide(color: c.borderHairline, width: 1),
                  ),
                ),
                child: scrollPane(
                  node.sidebar!,
                  NodeRenderer.render(node.sidebar!, inner),
                ),
              ),
              if (node.sidebarResizable)
                UiResizableSash(
                  key: const ValueKey('shell_sidebar_sash'),
                  semanticsIdentifier: 'key:shell-sash-sidebar',
                  label: 'Resize sidebar',
                  enabled: ctx.enabled,
                  onDelta: (dx) {
                    setState(() {
                      _sidebarWidth = (effectiveSidebar + dx).clamp(
                        kShellSidebarMinWidth,
                        kShellSidebarMaxWidth,
                      );
                    });
                  },
                  onReset: () =>
                      setState(() => _sidebarWidth = kShellSidebarDefaultWidth),
                ),
            ],
            if (boundedWidth)
              Expanded(child: paddedMainArea)
            else
              paddedMainArea,
            if (showInspector) ...[
              UiResizableSash(
                key: const ValueKey('shell_inspector_sash'),
                semanticsIdentifier: 'key:shell-sash-inspector',
                label: 'Resize inspector',
                enabled: ctx.enabled,
                onDelta: (dx) {
                  // Inspector sits on the right rail: dragging left (-dx) widens it.
                  setState(() {
                    _inspectorWidth = (effectiveInspector - dx).clamp(
                      kShellInspectorMinWidth,
                      kShellInspectorMaxWidth,
                    );
                  });
                },
                onReset: () => setState(
                  () => _inspectorWidth = kShellInspectorDefaultWidth,
                ),
              ),
              Container(
                key: const ValueKey('shell-inspector-pane'),
                width: effectiveInspector,
                padding: const EdgeInsets.fromLTRB(10, 10, 10, 10),
                decoration: BoxDecoration(
                  color: c.surfaceSunk,
                  border: Border(
                    left: BorderSide(color: c.borderHairline, width: 1),
                  ),
                ),
                child: scrollPane(
                  node.inspector!,
                  NodeRenderer.render(node.inspector!, inner),
                ),
              ),
            ],
          ],
        );

        final paddedPanes = isEdgeToEdge
            ? panesRow
            : Padding(
                padding: const EdgeInsets.fromLTRB(8, 6, 8, 8),
                child: panesRow,
              );

        if (node.toolbar == null) {
          if (sidebarToggle == null && inspectorToggle == null) {
            return paddedPanes;
          }
          final toggleStrip = Padding(
            padding: const EdgeInsets.fromLTRB(8, 6, 8, 0),
            child: Row(
              children: [?sidebarToggle, const Spacer(), ?inspectorToggle],
            ),
          );
          return Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            mainAxisSize: boundedHeight ? MainAxisSize.max : MainAxisSize.min,
            children: [
              toggleStrip,
              if (boundedHeight) Expanded(child: paddedPanes) else paddedPanes,
            ],
          );
        }

        final headerBar = Container(
          key: const ValueKey('shell-header-bar'),
          constraints: const BoxConstraints(minHeight: 40),
          padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 3),
          decoration: BoxDecoration(
            color: c.surfaceCard,
            border: Border(bottom: BorderSide(color: c.borderHairline)),
          ),
          child: Row(
            mainAxisSize: boundedWidth ? MainAxisSize.max : MainAxisSize.min,
            children: [
              if (sidebarToggle != null) ...[
                sidebarToggle,
                const SizedBox(width: 6),
              ],
              if (node.toolbar != null)
                if (boundedWidth)
                  Expanded(child: NodeRenderer.render(node.toolbar!, inner))
                else
                  NodeRenderer.render(node.toolbar!, inner)
              else if (boundedWidth)
                const Spacer(),
              if (inspectorToggle != null) ...[
                const SizedBox(width: 6),
                inspectorToggle,
              ],
            ],
          ),
        );

        return Column(
          mainAxisSize: boundedHeight ? MainAxisSize.max : MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            headerBar,
            if (boundedHeight) Expanded(child: paddedPanes) else paddedPanes,
          ],
        );
      },
    );
  }
}
