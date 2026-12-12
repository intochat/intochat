import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../primitives/surfaces/resizable_sash.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../core/node_renderer.dart';
import '../node_context.dart';

const double kCompactSplitPaneBreakpoint = 640;

Widget renderSplitPane(SplitPaneNode node, NodeContext ctx) =>
    _SplitPaneWidget(node: node, ctx: ctx);

class _SplitPaneWidget extends StatefulWidget {
  const _SplitPaneWidget({required this.node, required this.ctx});

  final SplitPaneNode node;
  final NodeContext ctx;

  @override
  State<_SplitPaneWidget> createState() => _SplitPaneWidgetState();
}

class _SplitPaneWidgetState extends State<_SplitPaneWidget> {
  double? _draggedExtent;
  bool _compactDrawerOpen = false;
  bool _hoverDrawerToggle = false;
  bool _focusDrawerToggle = false;
  bool _trailingOverlayOpen = true;

  @override
  void didUpdateWidget(covariant _SplitPaneWidget oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.node.leadingExtent != widget.node.leadingExtent ||
        oldWidget.node.trailingFraction != widget.node.trailingFraction) {
      _draggedExtent = null;
    }
    if (widget.node.trailingDrawer == true &&
        (oldWidget.node.trailingDrawer != true ||
            oldWidget.node.trailing != widget.node.trailing)) {
      _trailingOverlayOpen = true;
    }
  }

  Duration _motion(BuildContext context, Duration base) =>
      MediaQuery.disableAnimationsOf(context) ? Duration.zero : base;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final node = widget.node;
    final ctx = widget.ctx;

    return LayoutBuilder(
      builder: (context, constraints) {
        final leading = NodeRenderer.render(node.leading, ctx.deeper());
        final trailing = NodeRenderer.render(node.trailing, ctx.deeper());
        final stretch = constraints.hasBoundedHeight;
        final leadingScrolls = !NodeRenderer.fills(node.leading);
        final trailingScrolls = !NodeRenderer.fills(node.trailing);
        final gap = node.gap.clamp(0.0, 128.0);
        final requested = (_draggedExtent ?? node.leadingExtent).clamp(
          0.0,
          1200.0,
        );

        final leadingPane = stretch && leadingScrolls
            ? SingleChildScrollView(
                primary: false,
                padding: const EdgeInsets.only(right: 4, bottom: 16),
                child: leading,
              )
            : leading;
        final trailingPane = stretch && trailingScrolls
            ? SingleChildScrollView(
                primary: false,
                padding: const EdgeInsets.only(bottom: 16),
                child: trailing,
              )
            : trailing;

        if (!constraints.hasBoundedWidth) {
          return Row(
            crossAxisAlignment: stretch
                ? CrossAxisAlignment.stretch
                : CrossAxisAlignment.start,
            spacing: gap,
            children: [
              SizedBox(width: requested, child: leadingPane),
              trailingPane,
            ],
          );
        }

        final availWidth = constraints.maxWidth;
        final isTrailingDrawer = node.trailingDrawer == true;
        final collapseAt =
            node.collapseBreakpoint ??
            (isTrailingDrawer ? 1024.0 : kCompactSplitPaneBreakpoint);

        if (isTrailingDrawer && availWidth < collapseAt) {
          return _buildTrailingOverlay(
            context,
            c: c,
            availWidth: availWidth,
            leading: leadingPane,
            trailing: trailingPane,
            interactive: ctx.interactive,
          );
        }

        // Compact responsive collapse (< 640px): render a crisp sidebar toggle
        // bar + collapsible sunken drawer above/over the main trailing pane.
        if (availWidth < collapseAt) {
          return _buildCompact(
            context,
            c: c,
            leading: leading,
            trailing: trailingPane,
            stretch: stretch,
            interactive: ctx.interactive,
          );
        }

        final sashWidth = math.max(8.0, gap);
        final minLeading = math.min(
          isTrailingDrawer ? 280.0 : 120.0,
          availWidth * 0.28,
        );
        final maxLeading = math.max(
          minLeading,
          availWidth - sashWidth - math.min(200.0, availWidth * 0.30),
        );
        final defaultLeading = isTrailingDrawer && node.trailingFraction != null
            ? (availWidth - sashWidth) *
                  (1.0 - node.trailingFraction!.clamp(0.35, 0.72))
            : requested;
        final effectiveLeading = availWidth <= sashWidth + 24
            ? math.max(0.0, (availWidth - sashWidth) * 0.5)
            : (_draggedExtent ?? defaultLeading).clamp(minLeading, maxLeading);

        void nudge(double delta) {
          if (!ctx.interactive) return;
          setState(() {
            final base = _draggedExtent ?? effectiveLeading;
            _draggedExtent = (base + delta).clamp(minLeading, maxLeading);
          });
        }

        return Row(
          crossAxisAlignment: stretch
              ? CrossAxisAlignment.stretch
              : CrossAxisAlignment.start,
          children: [
            SizedBox(width: effectiveLeading, child: leadingPane),
            UiResizableSash(
              key: const ValueKey('split_pane_sash'),
              label: 'Resize sidebar',
              hitWidth: sashWidth,
              enabled: ctx.interactive,
              onDelta: nudge,
              onReset: () => setState(() => _draggedExtent = null),
            ),
            Expanded(child: trailingPane),
          ],
        );
      },
    );
  }

  Widget _buildCompact(
    BuildContext context, {
    required UiColors c,
    required Widget leading,
    required Widget trailing,
    required bool stretch,
    required bool interactive,
  }) {
    void toggleDrawer() {
      if (!interactive) return;
      setState(() => _compactDrawerOpen = !_compactDrawerOpen);
    }

    final headerBar = Padding(
      padding: const EdgeInsets.only(bottom: 8),
      child: Align(
        alignment: Alignment.centerLeft,
        child: Semantics(
          button: true,
          toggled: _compactDrawerOpen,
          label: _compactDrawerOpen ? 'Hide navigation' : 'Show navigation',
          child: FocusableActionDetector(
            enabled: interactive,
            onShowFocusHighlight: (f) => setState(() => _focusDrawerToggle = f),
            onShowHoverHighlight: (h) => setState(() => _hoverDrawerToggle = h),
            mouseCursor: interactive
                ? SystemMouseCursors.click
                : MouseCursor.defer,
            actions: {
              ActivateIntent: CallbackAction<ActivateIntent>(
                onInvoke: (_) {
                  toggleDrawer();
                  return null;
                },
              ),
            },
            child: GestureDetector(
              key: const ValueKey('split_pane_drawer_toggle'),
              behavior: HitTestBehavior.opaque,
              onTap: interactive ? toggleDrawer : null,
              child: AnimatedContainer(
                duration: _motion(context, UiTokens.of(context).fast),
                height: 32,
                padding: const EdgeInsets.symmetric(horizontal: 10),
                decoration: BoxDecoration(
                  color: _compactDrawerOpen
                      ? c.accentTint
                      : (_hoverDrawerToggle ? c.hoverOverlay : c.surfaceCard),
                  borderRadius: BorderRadius.circular(
                    UiTokens.of(context).button,
                  ),
                  border: Border.all(
                    color: _focusDrawerToggle || _compactDrawerOpen
                        ? c.accent
                        : c.borderInput,
                  ),
                  boxShadow: _focusDrawerToggle
                      ? [
                          BoxShadow(
                            color: c.ring,
                            spreadRadius: 3,
                            blurRadius: 0,
                          ),
                        ]
                      : null,
                ),
                child: Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    Icon(
                      LucideIcons.panelLeft,
                      size: 15,
                      color: _compactDrawerOpen ? c.accent : c.textStrong,
                    ),
                    const SizedBox(width: 6),
                    Text(
                      'Navigation',
                      style: UiType.textStyle(
                        12.5,
                        weight: FontWeight.w600,
                        color: _compactDrawerOpen ? c.accent : c.textStrong,
                      ),
                    ),
                  ],
                ),
              ),
            ),
          ),
        ),
      ),
    );

    final drawerPanel = _compactDrawerOpen
        ? Container(
            key: const ValueKey('split_pane_compact_drawer'),
            margin: const EdgeInsets.only(bottom: 12),
            padding: const EdgeInsets.all(10),
            constraints: const BoxConstraints(maxHeight: 280),
            decoration: BoxDecoration(
              color: c.surfaceSunk,
              borderRadius: BorderRadius.circular(UiTokens.of(context).card),
              border: Border.all(color: c.borderHairline),
            ),
            child: SingleChildScrollView(primary: false, child: leading),
          )
        : const SizedBox.shrink();

    return Column(
      mainAxisSize: stretch ? MainAxisSize.max : MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        headerBar,
        drawerPanel,
        if (stretch) Expanded(child: trailing) else trailing,
      ],
    );
  }

  Widget _buildTrailingOverlay(
    BuildContext context, {
    required UiColors c,
    required double availWidth,
    required Widget leading,
    required Widget trailing,
    required bool interactive,
  }) {
    final panelWidth = math.min(availWidth * 0.92, 560.0);
    return Stack(
      children: [
        Positioned.fill(child: leading),
        if (!_trailingOverlayOpen)
          Positioned(
            top: 10,
            right: 12,
            child: Semantics(
              button: true,
              label: 'Open artifact drawer',
              child: MouseRegion(
                cursor: interactive
                    ? SystemMouseCursors.click
                    : MouseCursor.defer,
                child: GestureDetector(
                  key: const ValueKey('split_pane_trailing_toggle'),
                  onTap: interactive
                      ? () => setState(() => _trailingOverlayOpen = true)
                      : null,
                  child: Container(
                    height: 30,
                    padding: const EdgeInsets.symmetric(horizontal: 10),
                    decoration: BoxDecoration(
                      color: c.accentTint,
                      borderRadius: BorderRadius.circular(
                        UiTokens.of(context).sm,
                      ),
                      border: Border.all(
                        color: c.accent.withValues(alpha: 0.4),
                      ),
                    ),
                    child: Row(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        Icon(LucideIcons.panelRight, size: 14, color: c.accent),
                        const SizedBox(width: 6),
                        Text(
                          'Artifact',
                          style: UiType.textStyle(
                            12,
                            weight: FontWeight.w600,
                            color: c.accent,
                          ),
                        ),
                      ],
                    ),
                  ),
                ),
              ),
            ),
          ),
        if (_trailingOverlayOpen) ...[
          Positioned.fill(
            child: GestureDetector(
              key: const ValueKey('split_pane_trailing_scrim'),
              behavior: HitTestBehavior.opaque,
              onTap: interactive
                  ? () => setState(() => _trailingOverlayOpen = false)
                  : null,
              child: ColoredBox(color: c.textStrong.withValues(alpha: 0.18)),
            ),
          ),
          Positioned(
            top: 0,
            right: 0,
            bottom: 0,
            width: panelWidth,
            child: Container(
              key: const ValueKey('split_pane_trailing_overlay'),
              decoration: BoxDecoration(
                color: c.surfaceElevated,
                border: Border(left: BorderSide(color: c.borderHairline)),
              ),
              child: trailing,
            ),
          ),
        ],
      ],
    );
  }
}
