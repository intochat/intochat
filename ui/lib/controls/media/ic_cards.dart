import 'dart:math' as math;

import 'package:flutter/widgets.dart';
import 'package:flutter_svg/flutter_svg.dart';
import 'package:naked_ui/naked_ui.dart';

import 'package:intochat_os_flutter_shell/theme/ic_icon.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/controls/models/ui_models.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_brand_icon.dart';
import 'package:intochat_os_flutter_shell/controls/actions/ic_button.dart';
import 'package:intochat_os_flutter_shell/controls/display/ic_status.dart';

export 'package:intochat_os_flutter_shell/controls/display/ic_brand_icon.dart';

final class IcHyperlinkPill extends StatelessWidget {
  const IcHyperlinkPill({
    super.key,
    required this.label,
    this.appIcon,
    this.brandAsset,
    this.inlineLink = false,
    this.onPressed,
    this.semanticsId,
  });

  final String label;
  final String? appIcon, brandAsset, semanticsId;
  final bool inlineLink;
  final VoidCallback? onPressed;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return NakedButton(
      onPressed: onPressed,
      semanticLabel: semanticsId ?? label,
      builder: (_, state, _) {
        final fg = state.isHovered ? t.colors.accentHover : t.colors.accent;
        if (inlineLink) {
          return Container(
            padding: const EdgeInsets.symmetric(horizontal: 2, vertical: 1),
            decoration: BoxDecoration(
              borderRadius: BorderRadius.circular(t.radii.sm),
              boxShadow: state.isFocused ? t.focusRing : const [],
            ),
            child: Row(
              mainAxisSize: MainAxisSize.min,
              spacing: 4,
              children: [
                if (brandAsset != null && brandAsset!.isNotEmpty)
                  IcBrandIcon(assetId: brandAsset!, size: 14)
                else if (appIcon != null && appIcon!.isNotEmpty)
                  IcIcon(name: appIcon!, size: 13, color: fg),
                Text(
                  label,
                  style: t.type.captionStrong.copyWith(
                    color: fg,
                    decoration: state.isHovered
                        ? TextDecoration.underline
                        : TextDecoration.none,
                    decorationColor: fg,
                  ),
                ),
              ],
            ),
          );
        }
        return AnimatedContainer(
          duration: t.motion.micro,
          curve: t.motion.easeOut,
          padding: EdgeInsets.symmetric(horizontal: t.space.p8, vertical: 4),
          decoration: BoxDecoration(
            color: state.isHovered
                ? t.colors.accent.withValues(alpha: 0.16)
                : t.colors.accentSoft,
            borderRadius: BorderRadius.circular(t.radii.pill),
            boxShadow: state.isFocused ? t.focusRing : const [],
          ),
          child: Row(
            mainAxisSize: MainAxisSize.min,
            spacing: 6,
            children: [
              if (brandAsset != null && brandAsset!.isNotEmpty)
                IcBrandIcon(assetId: brandAsset!, size: 16)
              else if (appIcon != null && appIcon!.isNotEmpty)
                IcIcon(name: appIcon!, size: 13, color: fg),
              Text(
                label,
                style: t.type.captionStrong.copyWith(color: fg),
              ),
            ],
          ),
        );
      },
    );
  }
}

final class IcTaskProgressCard extends StatefulWidget {
  const IcTaskProgressCard({
    super.key,
    required this.title,
    required this.steps,
    this.collapsible = true,
  });

  final String title;
  final List<TaskProgressStepUiModel> steps;
  final bool collapsible;

  @override
  State<IcTaskProgressCard> createState() => _IcTaskProgressCardState();
}

final class _IcTaskProgressCardState extends State<IcTaskProgressCard> {
  bool _open = true;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final doneCount = widget.steps
        .where((s) => s.status.toLowerCase() == 'done')
        .length;
    return Container(
      padding: EdgeInsets.all(t.space.p12),
      decoration: BoxDecoration(
        color: t.colors.surface,
        borderRadius: BorderRadius.circular(t.radii.card),
        border: Border.all(color: t.colors.border),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: t.space.p8,
        children: [
          NakedButton(
            onPressed: widget.collapsible
                ? () => setState(() => _open = !_open)
                : null,
            builder: (_, _, _) => Row(
              spacing: t.space.p8,
              children: [
                IcIcon(name: 'sparkles', size: 15, color: t.colors.accent),
                Expanded(child: Text(widget.title, style: t.type.controlLabel)),
                IcBadge(
                  label: '$doneCount/${widget.steps.length}',
                  tone: doneCount == widget.steps.length
                      ? IcStatusTone.done
                      : IcStatusTone.thinking,
                ),
                if (widget.collapsible)
                  IcIcon(
                    name: _open ? 'chevron-down' : 'chevron-right',
                    size: 14,
                  ),
              ],
            ),
          ),
          if (_open)
            for (final step in widget.steps)
              Row(
                spacing: t.space.p8,
                children: [
                  IcIcon(
                    name: switch (step.status.toLowerCase()) {
                      'done' => 'circle-check-big',
                      'working' => 'loader-circle',
                      'error' => 'triangle-alert',
                      _ => 'clock',
                    },
                    size: 13,
                    color: switch (step.status.toLowerCase()) {
                      'done' => t.colors.done,
                      'working' => t.colors.accent,
                      'error' => t.colors.fault,
                      _ => t.colors.inkMuted,
                    },
                  ),
                  Expanded(child: Text(step.label, style: t.type.caption)),
                ],
              ),
        ],
      ),
    );
  }
}

final class IcChartCard extends StatelessWidget {
  const IcChartCard({
    super.key,
    required this.title,
    required this.chartKind,
    required this.series,
    this.action,
  });

  final String title, chartKind;
  final List<ChartSeriesUiModel> series;
  final Widget? action;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final maxVal = series.fold<double>(
      1.0,
      (acc, s) => math.max(acc, math.max(s.value.abs(), s.target?.abs() ?? 0)),
    );
    return Container(
      padding: EdgeInsets.all(t.space.p14),
      decoration: BoxDecoration(
        color: t.colors.surface,
        borderRadius: BorderRadius.circular(t.radii.card),
        border: Border.all(color: t.colors.border),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: t.space.p10,
        children: [
          Row(
            spacing: t.space.p8,
            children: [
              Expanded(child: Text(title, style: t.type.h3)),
              IcBadge(label: chartKind.toUpperCase()),
              ?action,
            ],
          ),
          for (final item in series)
            Row(
              spacing: t.space.p8,
              children: [
                SizedBox(
                  width: 72,
                  child: Text(
                    item.label,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: t.type.caption,
                  ),
                ),
                Expanded(
                  child: LayoutBuilder(
                    builder: (_, box) {
                      final frac = (item.value.abs() / maxVal).clamp(0.0, 1.0);
                      return Container(
                        height: 10,
                        decoration: BoxDecoration(
                          color: t.colors.recessed,
                          borderRadius: BorderRadius.circular(4),
                        ),
                        alignment: Alignment.centerLeft,
                        child: Container(
                          width: box.maxWidth * frac,
                          decoration: BoxDecoration(
                            color: t.colors.accent,
                            borderRadius: BorderRadius.circular(4),
                          ),
                        ),
                      );
                    },
                  ),
                ),
                SizedBox(
                  width: 48,
                  child: Text(
                    item.value.toStringAsFixed(1),
                    textAlign: TextAlign.right,
                    style: t.type.codeSmall,
                  ),
                ),
              ],
            ),
        ],
      ),
    );
  }
}

final class IcMarkdrawCard extends StatelessWidget {
  const IcMarkdrawCard({
    super.key,
    required this.diagramId,
    required this.revision,
    required this.svgMarkup,
    this.openAction,
  });

  final String diagramId, svgMarkup;
  final int revision;
  final Widget? openAction;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Container(
      padding: EdgeInsets.all(t.space.p12),
      decoration: BoxDecoration(
        color: t.colors.surface,
        borderRadius: BorderRadius.circular(t.radii.card),
        border: Border.all(color: t.colors.border),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        spacing: t.space.p8,
        children: [
          Row(
            spacing: t.space.p8,
            children: [
              IcIcon(name: 'pen-tool', size: 15, color: t.colors.accent),
              Expanded(child: Text(diagramId, style: t.type.controlLabel)),
              IcBadge(label: 'Rev #$revision'),
              ?openAction,
            ],
          ),
          Container(
            height: 120,
            alignment: Alignment.center,
            decoration: BoxDecoration(
              color: t.colors.recessed,
              borderRadius: BorderRadius.circular(t.radii.button),
            ),
            child: svgMarkup.trim().startsWith('<svg')
                ? SvgPicture.string(svgMarkup, fit: BoxFit.contain)
                : Text('Markdraw diagram', style: t.type.caption),
          ),
        ],
      ),
    );
  }
}

final class IcVoiceClipCard extends StatelessWidget {
  const IcVoiceClipCard({
    super.key,
    required this.durationLabel,
    this.transcriptExcerpt,
    this.onPlay,
  });

  final String durationLabel;
  final String? transcriptExcerpt;
  final VoidCallback? onPlay;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    return Container(
      padding: EdgeInsets.all(t.space.p12),
      decoration: BoxDecoration(
        color: t.colors.surface,
        borderRadius: BorderRadius.circular(t.radii.card),
        border: Border.all(color: t.colors.border),
      ),
      child: Row(
        spacing: t.space.p10,
        children: [
          IcIconButton(
            icon: 'play',
            tooltip: 'Play voice clip',
            size: 32,
            onPressed: onPlay,
          ),
          Expanded(
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.start,
              spacing: 2,
              children: [
                Text(
                  transcriptExcerpt?.isNotEmpty == true
                      ? transcriptExcerpt!
                      : 'Voice note',
                  maxLines: 2,
                  overflow: TextOverflow.ellipsis,
                  style: t.type.controlLabel,
                ),
                Text(durationLabel, style: t.type.caption),
              ],
            ),
          ),
          IcIcon(name: 'mic', size: 15, color: t.colors.accent),
        ],
      ),
    );
  }
}

final class IcMetricCard extends StatelessWidget {
  const IcMetricCard({
    super.key,
    required this.label,
    required this.value,
    this.delta,
    this.deltaTone = 'neutral',
    this.icon,
  });

  final String label, value, deltaTone;
  final String? delta, icon;

  @override
  Widget build(BuildContext context) {
    final t = IcTheme.of(context);
    final tone = switch (deltaTone.toLowerCase()) {
      'done' || 'ok' || 'positive' => IcStatusTone.done,
      'error' || 'fault' || 'danger' => IcStatusTone.fault,
      'working' || 'warn' => IcStatusTone.thinking,
      'accent' => IcStatusTone.accent,
      _ => IcStatusTone.neutral,
    };
    return Container(
      padding: EdgeInsets.all(t.space.p14),
      decoration: BoxDecoration(
        color: t.colors.surface,
        borderRadius: BorderRadius.circular(t.radii.card),
        border: Border.all(color: t.colors.border),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.start,
        spacing: t.space.p6,
        children: [
          Row(
            spacing: t.space.p6,
            children: [
              if (icon != null && icon!.isNotEmpty)
                IcIcon(name: icon!, size: 14, color: t.colors.accent),
              Expanded(child: Text(label, style: t.type.caption)),
            ],
          ),
          Text(value, style: t.type.h2),
          if (delta != null && delta!.isNotEmpty)
            IcBadge(label: delta!, tone: tone),
        ],
      ),
    );
  }
}
