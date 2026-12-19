import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../theme/tokens/ui_tokens.dart';
import '../../theme/tokens/ui_type.dart';
import '../overlays/menu.dart';
import 'button.dart';

/// Structured descriptor for an action inside [UiOverflowSafeActionRow],
/// enabling both intrinsic width budgeting and native `"More"` [UiMenu]
/// overflow items when space is constrained.
final class UiOverflowActionItem {
  const UiOverflowActionItem({
    required this.widget,
    this.label = '',
    this.iconName,
    this.onPressed,
    this.isDanger = false,
    this.enabled = true,
    this.compact = false,
    this.isIconOnly = false,
    this.minWidth,
  });

  final Widget widget;
  final String label;
  final String? iconName;
  final VoidCallback? onPressed;
  final bool isDanger;
  final bool enabled;
  final bool compact;
  final bool isIconOnly;
  final double? minWidth;
}

/// Overflow-safe horizontal action row (`FigCraft` `Layout/OverflowSafeActionRow`)
/// that preserves intrinsic minimum button label widths (zero `"Uninst..."`
/// ellipsis clipping) and spills trailing low-priority actions into a `"More"`
/// [UiMenu] (`···`) when constrained by [maxVisible] or available width.
final class UiOverflowSafeActionRow extends StatelessWidget {
  const UiOverflowSafeActionRow({
    super.key,
    required this.actions,
    this.items,
    this.maxVisible = 3,
    this.overflowLabel = 'More',
    this.gap = 8.0,
    this.alignment = MainAxisAlignment.start,
    this.automationName,
  });

  final List<Widget> actions;
  final List<UiOverflowActionItem>? items;
  final int maxVisible;
  final String overflowLabel;
  final double gap;
  final MainAxisAlignment alignment;
  final String? automationName;

  List<UiOverflowActionItem> _effectiveItems() {
    if (items != null && items!.isNotEmpty) {
      return [
        for (final item in items!)
          if (item.widget is UiMixButton)
            UiOverflowActionItem(
              widget: _unclippedButton(item.widget as UiMixButton),
              label: item.label,
              iconName: item.iconName,
              onPressed: item.onPressed,
              isDanger: item.isDanger,
              enabled: item.enabled,
              compact: item.compact,
              isIconOnly: item.isIconOnly,
              minWidth: item.minWidth,
            )
          else
            item,
      ];
    }
    return [
      for (final w in actions)
        if (w is UiMixButton)
          UiOverflowActionItem(
            widget: _unclippedButton(w),
            label: w.label,
            iconName: w.icon,
            onPressed: w.onPressed,
            isDanger:
                w.preset == UiMixButtonStyle.danger ||
                w.preset == UiMixButtonStyle.dangerPrimary,
            enabled: w.enabled,
            compact: w.compact,
          )
        else
          UiOverflowActionItem(widget: w),
    ];
  }

  static Widget _unclippedButton(UiMixButton btn) {
    if (!btn.allowEllipsis) return btn;
    return UiMixButton(
      key: btn.key,
      label: btn.label,
      onPressed: btn.onPressed,
      style: btn.style,
      preset: btn.preset,
      size: btn.size,
      icon: btn.icon,
      iconData: btn.iconData,
      leading: btn.leading,
      trailing: btn.trailing,
      loading: btn.loading,
      enabled: btn.enabled,
      compact: btn.compact,
      fullWidth: false,
      focusNode: btn.focusNode,
      tooltip: btn.tooltip,
      semanticsId: btn.semanticsId,
      semanticsLabel: btn.semanticsLabel,
      allowEllipsis: false,
    );
  }

  double _estimateItemWidth(BuildContext context, UiOverflowActionItem item) {
    final tokens = UiTokens.of(context);
    if (item.isIconOnly) return item.minWidth ?? 36.0;
    final label = item.label.trim();
    if (label.isEmpty) return item.minWidth ?? 36.0;
    final tp = TextPainter(
      text: TextSpan(
        text: label,
        style: UiType.textStyle(13, weight: FontWeight.w600),
      ),
      textDirection: Directionality.of(context),
      textScaler: MediaQuery.textScalerOf(context),
      maxLines: 1,
    )..layout();
    final hPad = item.compact ? tokens.controlPadXSm : tokens.controlPadXMd;
    final hasIcon =
        (item.iconName != null && item.iconName!.isNotEmpty) ||
        (item.widget is UiMixButton &&
            ((item.widget as UiMixButton).iconData != null ||
                (item.widget as UiMixButton).leading != null));
    final estimated = tp.width + (hPad * 2) + (hasIcon ? 21.0 : 0.0) + 6.0;
    return item.minWidth != null
        ? math.max(item.minWidth!, estimated)
        : estimated;
  }

  @override
  Widget build(BuildContext context) {
    final effective = _effectiveItems();
    if (effective.isEmpty) return const SizedBox.shrink();

    final maxInline = maxVisible <= 0 ? 0 : maxVisible;
    final semantics = (automationName ?? '').trim();

    Widget buildWithCount(int inlineCount) {
      final safeCount = inlineCount.clamp(0, effective.length);
      final visible = effective.sublist(0, safeCount);
      final overflow = effective.sublist(safeCount);

      final row = Row(
        mainAxisSize: MainAxisSize.min,
        mainAxisAlignment: alignment,
        children: [
          for (var i = 0; i < visible.length; i++) ...[
            if (i > 0) SizedBox(width: gap),
            visible[i].widget,
          ],
          if (overflow.isNotEmpty) ...[
            if (visible.isNotEmpty) SizedBox(width: gap),
            _buildOverflowMenu(overflow),
          ],
        ],
      );

      return semantics.isEmpty
          ? row
          : Semantics(container: true, label: semantics, child: row);
    }

    return LayoutBuilder(
      builder: (context, constraints) {
        if (!constraints.hasBoundedWidth || !constraints.maxWidth.isFinite) {
          return buildWithCount(math.min(maxInline, effective.length));
        }

        final maxWidth = constraints.maxWidth;
        const overflowBtnWidth = 34.0;
        final cap = math.min(maxInline, effective.length);

        var used = 0.0;
        var count = 0;
        for (var i = 0; i < cap; i++) {
          final itemWidth = _estimateItemWidth(context, effective[i]);
          final nextWidth = used + (count > 0 ? gap : 0.0) + itemWidth;
          final willHaveOverflow = (i + 1) < effective.length;
          final required =
              nextWidth + (willHaveOverflow ? gap + overflowBtnWidth : 0.0);
          if (required <= maxWidth) {
            used = nextWidth;
            count++;
          } else {
            break;
          }
        }

        // Always keep at least one primary action visible when width permits
        // a single button + overflow trigger, or fall back to pure overflow menu.
        if (count == 0 && cap > 0) {
          final firstWidth = _estimateItemWidth(context, effective.first);
          final hasMore = effective.length > 1;
          final needed = firstWidth + (hasMore ? gap + overflowBtnWidth : 0.0);
          if (needed <= maxWidth) {
            count = 1;
          }
        }

        return buildWithCount(count);
      },
    );
  }

  Widget _buildOverflowMenu(List<UiOverflowActionItem> overflow) {
    final menuChildren = <Map<String, Object?>>[];
    for (var i = 0; i < overflow.length; i++) {
      final item = overflow[i];
      if (item.label.trim().isNotEmpty && item.onPressed != null) {
        menuChildren.add({
          'kind': 1,
          'text': item.label.trim(),
          if (item.iconName != null && item.iconName!.isNotEmpty)
            'icon': item.iconName,
          if (item.isDanger) 'tone': 'danger',
          '_index': i,
        });
      } else {
        menuChildren.add({'kind': 5, '_index': i});
      }
    }

    return UiMenu(
      key: const ValueKey('action-row-overflow-menu'),
      node: {
        'text': overflowLabel.trim().isEmpty ? 'More' : overflowLabel.trim(),
        'icon': 'ellipsis',
        'children': menuChildren,
      },
      action: (entry) {
        final idx = entry['_index'];
        if (idx is int && idx >= 0 && idx < overflow.length) {
          final item = overflow[idx];
          return item.enabled ? item.onPressed : null;
        }
        return null;
      },
      reference: (entry) {
        final idx = entry['_index'];
        if (idx is int && idx >= 0 && idx < overflow.length) {
          return Padding(
            padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 3),
            child: overflow[idx].widget,
          );
        }
        return const SizedBox.shrink();
      },
    );
  }
}

/// Convenience alias icon exposed for callers building overflow triggers.
const IconData kOverflowMenuIcon = LucideIcons.ellipsis;
