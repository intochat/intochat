import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../../theme/tokens/ui_type.dart';
import '../actions/icon_button.dart';
import '../core/transition_primitives.dart';
import 'resizable_sash.dart';

part 'split_pane_compact.dart';

const double kCompactUiSplitPaneBreakpoint = 640;

final class UiSplitPane extends StatefulWidget {
  const UiSplitPane({
    super.key,
    required this.leading,
    required this.trailing,
    this.leadingExtent = 280,
    this.gap = 16,
    this.trailingDrawer,
    this.collapseBreakpoint,
    this.trailingFraction,
    this.sidebarCollapsible,
    this.minLeadingExtent,
    this.maxLeadingExtent,
    this.extentStorageKey,
    this.leadingScrolls = false,
    this.trailingScrolls = false,
    this.interactive = true,
  });

  final Widget leading;
  final Widget trailing;
  final double leadingExtent;
  final double gap;
  final bool? trailingDrawer;
  final double? collapseBreakpoint;
  final double? trailingFraction;
  final bool? sidebarCollapsible;
  final double? minLeadingExtent;
  final double? maxLeadingExtent;
  final String? extentStorageKey;
  final bool leadingScrolls;
  final bool trailingScrolls;
  final bool interactive;

  @visibleForTesting
  static void clearPersistedExtents() =>
      _UiSplitPaneState._persistedExtents.clear();

  @override
  State<UiSplitPane> createState() => _UiSplitPaneState();
}

class _UiSplitPaneState extends State<UiSplitPane> {
  static final Map<String, double> _persistedExtents = <String, double>{};

  double? _draggedExtent;
  bool _sidebarCollapsed = false;
  bool _compactDrawerOpen = false;
  bool _hoverDrawerToggle = false;
  bool _focusDrawerToggle = false;
  bool _trailingOverlayOpen = true;

  @override
  void initState() {
    super.initState();
    final key = widget.extentStorageKey?.trim();
    if (key != null && key.isNotEmpty) {
      _draggedExtent = _persistedExtents[key];
    }
  }

  @override
  void didUpdateWidget(covariant UiSplitPane oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.extentStorageKey != widget.extentStorageKey) {
      final key = widget.extentStorageKey?.trim();
      _draggedExtent = (key != null && key.isNotEmpty)
          ? _persistedExtents[key]
          : null;
    } else if (oldWidget.leadingExtent != widget.leadingExtent ||
        oldWidget.trailingFraction != widget.trailingFraction) {
      final key = widget.extentStorageKey?.trim();
      if (key == null || key.isEmpty) {
        _draggedExtent = null;
      }
    }
    if (widget.trailingDrawer == true &&
        (oldWidget.trailingDrawer != true ||
            oldWidget.trailing != widget.trailing)) {
      _trailingOverlayOpen = true;
    }
  }

  void _saveExtent(double? value) {
    final key = widget.extentStorageKey?.trim();
    if (key != null && key.isNotEmpty) {
      if (value == null) {
        _persistedExtents.remove(key);
      } else {
        _persistedExtents[key] = value;
      }
    }
  }

  Duration _motion(BuildContext context, Duration base) =>
      UiMotion.effectiveDuration(context, base);

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);

    return LayoutBuilder(
      builder: (context, constraints) {
        final stretch = constraints.hasBoundedHeight;
        final gap = widget.gap.clamp(0.0, 128.0);
        final requested = (_draggedExtent ?? widget.leadingExtent).clamp(
          0.0,
          1200.0,
        );

        final leadingPane = stretch && widget.leadingScrolls
            ? SingleChildScrollView(
                primary: false,
                padding: const EdgeInsets.only(right: 4, bottom: 16),
                child: widget.leading,
              )
            : widget.leading;
        final trailingPane = stretch && widget.trailingScrolls
            ? SingleChildScrollView(
                primary: false,
                padding: const EdgeInsets.only(bottom: 16),
                child: widget.trailing,
              )
            : widget.trailing;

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
        final isTrailingDrawer = widget.trailingDrawer == true;
        final collapseAt =
            widget.collapseBreakpoint ??
            (isTrailingDrawer ? 1024.0 : kCompactUiSplitPaneBreakpoint);

        if (isTrailingDrawer && availWidth < collapseAt) {
          return _buildTrailingOverlay(
            context,
            c: c,
            availWidth: availWidth,
            leading: leadingPane,
            trailing: trailingPane,
            interactive: widget.interactive,
          );
        }

        if (availWidth < collapseAt) {
          return _buildCompact(
            context,
            c: c,
            leading: widget.leading,
            trailing: trailingPane,
            stretch: stretch,
            interactive: widget.interactive,
          );
        }

        final sashWidth = math.max(8.0, gap);
        final defaultMinLeading = math.min(
          isTrailingDrawer ? 280.0 : 120.0,
          availWidth * 0.28,
        );
        final minLeading = math.min(
          widget.minLeadingExtent ?? defaultMinLeading,
          availWidth * 0.5,
        );
        final defaultMaxLeading = math.max(
          minLeading,
          availWidth - sashWidth - math.min(200.0, availWidth * 0.30),
        );
        final maxLeading = math.max(
          minLeading,
          math.min(
            widget.maxLeadingExtent ?? defaultMaxLeading,
            defaultMaxLeading,
          ),
        );
        final defaultLeading =
            isTrailingDrawer && widget.trailingFraction != null
            ? (availWidth - sashWidth) *
                  (1.0 - widget.trailingFraction!.clamp(0.35, 0.72))
            : requested;
        final effectiveLeading = availWidth <= sashWidth + 24
            ? math.max(0.0, (availWidth - sashWidth) * 0.5)
            : (_draggedExtent ?? defaultLeading).clamp(minLeading, maxLeading);

        void nudge(double delta) {
          if (!widget.interactive) return;
          setState(() {
            final base = _draggedExtent ?? effectiveLeading;
            final next = (base + delta).clamp(minLeading, maxLeading);
            _draggedExtent = next;
            _saveExtent(next);
          });
        }

        final canCollapse = widget.sidebarCollapsible == true;

        if (canCollapse && _sidebarCollapsed) {
          return Row(
            crossAxisAlignment: stretch
                ? CrossAxisAlignment.stretch
                : CrossAxisAlignment.start,
            children: [
              Align(
                alignment: Alignment.topLeft,
                child: Padding(
                  padding: const EdgeInsets.only(top: 6, right: 8),
                  child: UiMixIconButton(
                    key: const ValueKey('split_pane_sidebar_toggle'),
                    icon: LucideIcons.panelLeftOpen,
                    tooltip: 'Show sidebar',
                    enabled: widget.interactive,
                    onPressed: widget.interactive
                        ? () => setState(() => _sidebarCollapsed = false)
                        : null,
                  ),
                ),
              ),
              Expanded(child: trailingPane),
            ],
          );
        }

        return Row(
          crossAxisAlignment: stretch
              ? CrossAxisAlignment.stretch
              : CrossAxisAlignment.start,
          children: [
            SizedBox(
              width: effectiveLeading,
              child: canCollapse
                  ? Stack(
                      children: [
                        Positioned.fill(child: leadingPane),
                        Positioned(
                          top: 4,
                          right: 4,
                          child: UiMixIconButton(
                            key: const ValueKey('split_pane_sidebar_toggle'),
                            icon: LucideIcons.panelLeftClose,
                            tooltip: 'Collapse sidebar',
                            size: tokens.iconButtonSmallSize,
                            iconSize: 14,
                            enabled: widget.interactive,
                            onPressed: widget.interactive
                                ? () => setState(() => _sidebarCollapsed = true)
                                : null,
                          ),
                        ),
                      ],
                    )
                  : leadingPane,
            ),
            UiResizableSash(
              key: const ValueKey('split_pane_sash'),
              label: 'Resize sidebar',
              hitWidth: sashWidth,
              enabled: widget.interactive,
              onDelta: nudge,
              onReset: () {
                setState(() => _draggedExtent = null);
                _saveExtent(null);
              },
            ),
            Expanded(child: trailingPane),
          ],
        );
      },
    );
  }

  void _rebuild(VoidCallback fn) => setState(fn);
}
