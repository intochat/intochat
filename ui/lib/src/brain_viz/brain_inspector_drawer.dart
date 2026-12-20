import 'dart:math' as math;

import 'package:flutter/material.dart';
import 'package:flutter_svg/flutter_svg.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../primitives/primitives.dart';
import '../theme/colors/ui_colors.dart';
import '../theme/mix/ui_theme.dart';
import '../theme/tokens/ui_shadows.dart';
import '../theme/tokens/ui_tokens.dart';
import 'brain_viz_models.dart';
import 'brain_viz_theme.dart';

part 'brain_inspector_drawer_views.dart';

enum _InspectorTab { waterfall, stateJson, signalJson, sourceCode }

class BrainInspectorDrawer extends StatefulWidget {
  const BrainInspectorDrawer({
    super.key,
    required this.inspection,
    required this.onClose,
    this.isLoading = false,
    this.highlightedTraceId,
    this.onSelectTrace,
    this.onClearTrace,
  });

  final BrainElementInspection inspection;
  final VoidCallback onClose;
  final bool isLoading;
  final String? highlightedTraceId;
  final ValueChanged<String>? onSelectTrace;
  final VoidCallback? onClearTrace;

  @override
  State<BrainInspectorDrawer> createState() => _BrainInspectorDrawerState();
}

class _BrainInspectorDrawerState extends State<BrainInspectorDrawer> {
  _InspectorTab _tab = _InspectorTab.waterfall;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final palette = BrainVizPalette.fromColors(c);
    final info = widget.inspection;

    return UiAcrylicSurface(
      key: ValueKey('brain-inspector-drawer-${info.elementId}'),
      strong: true,
      radius: tokens.panel,
      shadows: UiShadows.xl(c),
      padding: EdgeInsets.all(tokens.p16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          _buildHeader(c, tokens, info),
          SizedBox(height: tokens.p12),
          _buildMetricsRow(c, info),
          SizedBox(height: tokens.p12),
          _buildTabBar(c, tokens),
          SizedBox(height: tokens.p12),
          if (widget.isLoading)
            Padding(
              padding: EdgeInsets.only(bottom: tokens.p8),
              child: LinearProgressIndicator(
                minHeight: 2,
                color: c.accent,
                backgroundColor: c.surfaceSunk,
              ),
            ),
          Expanded(
            child: UiFadeThroughTransition(
              contentKey: '${info.elementId}:${_tab.name}',
              child: switch (_tab) {
                _InspectorTab.waterfall => _buildWaterfall(
                  c,
                  tokens,
                  palette,
                  info,
                ),
                _InspectorTab.stateJson => _buildCodeBox(
                  title: 'Redacted State JSON',
                  language: 'json',
                  code: info.redactedStateJson,
                ),
                _InspectorTab.signalJson => _buildCodeBox(
                  title: 'Signal Payload JSON',
                  language: 'json',
                  code: info.signalPayloadJson,
                ),
                _InspectorTab.sourceCode => _buildSourceView(c, info),
              },
            ),
          ),
        ],
      ),
    );
  }

  Widget _buildHeader(
    UiColors c,
    UiTokens tokens,
    BrainElementInspection info,
  ) {
    final hasTrace = info.traceId.isNotEmpty;
    final traceActive = hasTrace && widget.highlightedTraceId == info.traceId;

    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Row(
          children: [
            TagPill(
              label: info.elementKind.toUpperCase(),
              tone: TagTone.accent,
              icon: LucideIcons.brainCircuit,
            ),
            const SizedBox(width: 8),
            if (info.lobeId.isNotEmpty)
              Flexible(
                child: TagPill(label: info.lobeId, tone: TagTone.neutral),
              ),
            const Spacer(),
            UiMixIconButton(
              key: const ValueKey('brain-inspector-close'),
              onPressed: widget.onClose,
              icon: LucideIcons.x,
              size: 28,
              iconSize: 16,
              tooltip: 'Close inspector',
            ),
          ],
        ),
        const SizedBox(height: 8),
        Row(
          crossAxisAlignment: CrossAxisAlignment.center,
          children: [
            Container(
              width: 28,
              height: 28,
              padding: const EdgeInsets.all(5),
              decoration: BoxDecoration(
                color: c.surfaceSunk,
                borderRadius: BorderRadius.circular(tokens.sm),
                border: Border.all(color: c.borderHairline),
              ),
              child: SvgPicture.asset(
                'assets/icons/lan_mesh_node.svg',
                colorFilter: ColorFilter.mode(c.accent, BlendMode.srcIn),
              ),
            ),
            const SizedBox(width: 10),
            Expanded(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(
                    info.title,
                    maxLines: 2,
                    overflow: TextOverflow.ellipsis,
                    style: UiType.textStyle(
                      15,
                      weight: FontWeight.w700,
                      color: c.textStrong,
                    ),
                  ),
                  if (info.neuronUri.isNotEmpty) ...[
                    const SizedBox(height: 2),
                    Text(
                      info.neuronUri,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: UiType.tabularStyle(11.5, color: c.textMuted),
                    ),
                  ],
                ],
              ),
            ),
          ],
        ),
        if (hasTrace) ...[
          SizedBox(height: tokens.p8),
          Wrap(
            spacing: 6,
            runSpacing: 6,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              InkWell(
                key: const ValueKey('brain-inspector-trace-toggle'),
                borderRadius: BorderRadius.circular(tokens.pill),
                onTap: () {
                  if (traceActive) {
                    widget.onClearTrace?.call();
                  } else {
                    widget.onSelectTrace?.call(info.traceId);
                  }
                },
                child: TagPill(
                  label: traceActive
                      ? 'Trace ${info.traceId} (Focused)'
                      : 'Trace ${info.traceId}',
                  tone: traceActive ? TagTone.done : TagTone.accent,
                  icon: LucideIcons.gitCommitHorizontal,
                ),
              ),
            ],
          ),
        ],
      ],
    );
  }

  Widget _buildMetricsRow(UiColors c, BrainElementInspection info) {
    final hops = info.causalHops;
    final totalMs = hops.fold<double>(0.0, (sum, h) => sum + h.durationMs);
    final hasErrors = hops.any((h) => h.isError);
    final sparkline = hops.length >= 2
        ? [for (final h in hops) h.durationMs]
        : null;

    return Row(
      children: [
        Expanded(
          child: UiMetricTile(
            tileId: 'brain-hops-${info.elementId}',
            title: 'Causal hops',
            value: '${hops.length}',
            statusLabel: hasErrors ? 'Fault' : 'Healthy',
            statusTone: hasErrors ? TagTone.error : TagTone.done,
            leading: Icon(LucideIcons.gitFork, size: 15, color: c.accent),
          ),
        ),
        const SizedBox(width: 8),
        Expanded(
          child: UiMetricTile(
            tileId: 'brain-latency-${info.elementId}',
            title: 'Total latency',
            value: '${totalMs.toStringAsFixed(1)} ms',
            sparkline: sparkline,
            leading: SizedBox(
              width: 16,
              height: 16,
              child: SvgPicture.asset(
                'assets/icons/resonance_wave.svg',
                colorFilter: ColorFilter.mode(c.accent, BlendMode.srcIn),
              ),
            ),
          ),
        ),
      ],
    );
  }

  Widget _buildTabBar(UiColors c, UiTokens tokens) {
    final tabs = [
      (_InspectorTab.waterfall, 'Waterfall', LucideIcons.gitFork),
      (_InspectorTab.stateJson, 'State', LucideIcons.braces),
      (_InspectorTab.signalJson, 'Signal', LucideIcons.radio),
      (_InspectorTab.sourceCode, 'Source', LucideIcons.fileCode),
    ];

    return SingleChildScrollView(
      scrollDirection: Axis.horizontal,
      child: Row(
        children: [
          for (final (tab, label, icon) in tabs) ...[
            InkWell(
              key: ValueKey('brain-inspector-tab-${tab.name}'),
              borderRadius: BorderRadius.circular(tokens.sm),
              onTap: () => setState(() => _tab = tab),
              child: Container(
                padding: const EdgeInsets.symmetric(
                  horizontal: 10,
                  vertical: 6,
                ),
                decoration: BoxDecoration(
                  color: _tab == tab ? c.accentTint : c.surfaceSunk,
                  borderRadius: BorderRadius.circular(tokens.sm),
                  border: Border.all(
                    color: _tab == tab ? c.accentBorder : c.borderHairline,
                  ),
                ),
                child: Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    Icon(
                      icon,
                      size: 13,
                      color: _tab == tab ? c.accent : c.textMuted,
                    ),
                    const SizedBox(width: 5),
                    Text(
                      label,
                      style: UiType.textStyle(
                        12,
                        weight: _tab == tab ? FontWeight.w600 : FontWeight.w500,
                        color: _tab == tab ? c.textStrong : c.textMuted,
                      ),
                    ),
                  ],
                ),
              ),
            ),
            const SizedBox(width: 6),
          ],
        ],
      ),
    );
  }

}
