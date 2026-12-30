import 'dart:math' as math;

import 'package:flutter/widgets.dart';

import 'package:intochat_os_flutter_shell/controls/display/ic_heading.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';

final class IcPanel extends StatelessWidget {
  const IcPanel({
    super.key,
    required this.child,
    this.title,
    this.subtitle,
    this.surface = 'elevated',
    this.padding = 16,
  });

  final Widget child;
  final String? title;
  final String? subtitle;
  final String surface;
  final double padding;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final bg = switch (surface.toLowerCase()) {
      'recessed' => t.colors.recessed,
      'subtle' => t.colors.surfaceSubtle,
      'vellum' || 'acrylic' => t.colors.vellum,
      _ => t.colors.surface,
    };
    final borderColor = switch (surface.toLowerCase()) {
      'vellum' || 'acrylic' => t.colors.borderSpecular2,
      _ => t.colors.border,
    };
    return LayoutBuilder(
      builder: (_, constraints) {
        final boundedW = constraints.maxWidth.isFinite;
        return Container(
          padding: EdgeInsets.all(padding),
          decoration: BoxDecoration(
            color: bg,
            borderRadius: BorderRadius.circular(t.radii.cardV81),
            border: Border.all(color: borderColor),
          ),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: boundedW
                ? CrossAxisAlignment.stretch
                : CrossAxisAlignment.center,
            spacing: t.space.p10,
            children: [
              if ((title != null && title!.isNotEmpty) ||
                  (subtitle != null && subtitle!.isNotEmpty))
                Column(
                  mainAxisSize: MainAxisSize.min,
                  crossAxisAlignment: CrossAxisAlignment.start,
                  spacing: 2,
                  children: [
                    if (title != null && title!.isNotEmpty)
                      IcHeading(text: title!, level: 3),
                    if (subtitle != null && subtitle!.isNotEmpty)
                      Text(subtitle!, style: t.type.caption),
                  ],
                ),
              child,
            ],
          ),
        );
      },
    );
  }
}

final class IcSplitPane extends StatelessWidget {
  const IcSplitPane({
    super.key,
    required this.leading,
    required this.trailing,
    this.ratio = 0.25,
    this.leadingExtent = 260,
    this.gap = 16,
    this.leadingScrollable = true,
    this.trailingScrollable = true,
    this.shellFrame = false,
  });

  final Widget leading;
  final Widget trailing;
  final double ratio;
  final double leadingExtent;
  final double gap;
  final bool leadingScrollable;
  final bool trailingScrollable;
  final bool shellFrame;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return LayoutBuilder(
      builder: (ctx, constraints) {
        final maxW = constraints.maxWidth.isFinite
            ? constraints.maxWidth
            : 960.0;
        final boundedH = constraints.maxHeight.isFinite;
        final rawLead = boundedH && leadingScrollable
            ? SingleChildScrollView(child: leading)
            : leading;
        final rawTrail = boundedH && trailingScrollable
            ? SingleChildScrollView(child: trailing)
            : trailing;

        final paneRadius = BorderRadius.circular(t.radii.shellPane);
        final leadPane = shellFrame
            ? ClipRRect(
                borderRadius: paneRadius,
                child: Container(
                  decoration: BoxDecoration(
                    color: t.colors.vellumSidebar,
                    borderRadius: paneRadius,
                    border: Border.all(color: t.colors.borderSpecular),
                  ),
                  child: rawLead,
                ),
              )
            : rawLead;
        final trailPane = shellFrame
            ? ClipRRect(
                borderRadius: paneRadius,
                child: Container(
                  decoration: BoxDecoration(
                    color: t.colors.canvas,
                    borderRadius: paneRadius,
                    border: Border.all(color: t.colors.border),
                  ),
                  child: rawTrail,
                ),
              )
            : rawTrail;

        final effectiveGap = shellFrame ? t.space.p10 : gap;
        Widget content;
        if (maxW < 560) {
          if (boundedH) {
            final topH = math.min(
              260.0,
              math.max(120.0, (constraints.maxHeight - effectiveGap) * 0.4),
            );
            content = Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              spacing: effectiveGap,
              children: [
                SizedBox(height: topH, child: leadPane),
                Expanded(child: trailPane),
              ],
            );
          } else {
            content = Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              spacing: effectiveGap,
              children: [leadPane, trailPane],
            );
          }
        } else {
          final maxLead = ratio > 0.5
              ? math.max(360.0, maxW - 240.0 - effectiveGap)
              : 360.0;
          final useRatio =
              ratio > 0 &&
              ratio < 1 &&
              (!shellFrame || leadingExtent <= 0 || ratio > 0.5);
          final computed = useRatio
              ? (maxW * ratio).clamp(180.0, maxLead)
              : leadingExtent.clamp(180.0, 360.0);
          content = Row(
            crossAxisAlignment: boundedH
                ? CrossAxisAlignment.stretch
                : CrossAxisAlignment.start,
            spacing: effectiveGap,
            children: [
              SizedBox(width: computed, child: leadPane),
              Expanded(child: trailPane),
            ],
          );
        }

        if (!shellFrame) return content;
        return Container(
          color: t.colors.vellum,
          padding: EdgeInsets.all(t.space.p10),
          child: content,
        );
      },
    );
  }
}

final class IcGrid extends StatelessWidget {
  const IcGrid({
    super.key,
    required this.columns,
    required this.children,
    this.gap = 12,
  });

  final int columns;
  final List<Widget> children;
  final double gap;

  @override
  Widget build(BuildContext context) {
    final cols = math.max(1, columns);
    return LayoutBuilder(
      builder: (ctx, constraints) {
        final maxW = constraints.maxWidth.isFinite
            ? constraints.maxWidth
            : 800.0;
        final effectiveCols = maxW < 520 ? 1 : cols;
        final itemWidth = (maxW - gap * (effectiveCols - 1)) / effectiveCols;
        return Wrap(
          spacing: gap,
          runSpacing: gap,
          children: [
            for (final child in children)
              SizedBox(width: math.max(0, itemWidth), child: child),
          ],
        );
      },
    );
  }
}

final class IcDivider extends StatelessWidget {
  const IcDivider({super.key, this.label});

  final String? label;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    if (label == null || label!.isEmpty) {
      return Container(height: 1, color: t.colors.border);
    }
    return Row(
      spacing: t.space.p10,
      children: [
        Expanded(child: Container(height: 1, color: t.colors.border)),
        Text(label!, style: t.type.caption),
        Expanded(child: Container(height: 1, color: t.colors.border)),
      ],
    );
  }
}
