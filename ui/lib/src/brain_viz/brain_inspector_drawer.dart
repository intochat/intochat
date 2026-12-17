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

enum _InspectorTab { waterfall, stateJson, signalJson, sourceCode }

/// Slide-over inspection drawer for a clicked Lobe, Twin, Script, Edge, or
/// Signal Pulse in [WholeBrainScene] (`DESIGN.md` §21).
///
/// Displays tabular [UiMetricTile] telemetry, redacted `State` JSON, `Signal`
/// payload JSON, causal hop waterfall, and `.cs` / `.feature` source code via
/// [UiCodeFeatureBlock].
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

  Widget _buildWaterfall(
    UiColors c,
    UiTokens tokens,
    BrainVizPalette palette,
    BrainElementInspection info,
  ) {
    final hops = info.causalHops;
    if (hops.isEmpty) {
      return Center(
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            UiLottie(
              asset: 'assets/lottie/brain_resonance.json',
              width: 44,
              height: 44,
              fallbackIcon: 'gitFork',
              fallbackColor: c.textMuted,
            ),
            const SizedBox(height: 8),
            Text(
              'No causal trace hops captured for this element yet.',
              textAlign: TextAlign.center,
              style: UiType.textStyle(12.5, color: c.textMuted),
            ),
          ],
        ),
      );
    }

    var maxDur = 1.0;
    for (final h in hops) {
      if (h.durationMs > maxDur) maxDur = h.durationMs;
    }

    return ListView.separated(
      key: const ValueKey('brain-inspector-waterfall-list'),
      itemCount: hops.length,
      separatorBuilder: (_, _) => SizedBox(height: tokens.p8),
      itemBuilder: (context, index) {
        final hop = hops[index];
        final hopColor = palette.colorForActivity(
          hop.kind,
          isError: hop.isError,
        );
        final fraction = (hop.durationMs / maxDur).clamp(0.08, 1.0);

        return InkWell(
          borderRadius: BorderRadius.circular(tokens.sm),
          onTap: () {
            if (hop.traceId.isNotEmpty) {
              widget.onSelectTrace?.call(hop.traceId);
            }
          },
          child: Container(
            padding: EdgeInsets.all(tokens.p10),
            decoration: BoxDecoration(
              color: hop.isError ? c.errorBg : c.surfaceSunk,
              borderRadius: BorderRadius.circular(tokens.sm),
              border: Border.all(
                color: hop.isError
                    ? c.error.withValues(alpha: 0.45)
                    : c.borderHairline,
              ),
            ),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Row(
                  children: [
                    Icon(
                      hop.isError
                          ? LucideIcons.circleAlert
                          : LucideIcons.activity,
                      size: 12,
                      color: hopColor,
                    ),
                    const SizedBox(width: 6),
                    Expanded(
                      child: Text(
                        hop.signalOrMethod.isNotEmpty
                            ? hop.signalOrMethod
                            : hop.kind.label,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: UiType.textStyle(
                          12.5,
                          weight: FontWeight.w600,
                          color: c.textStrong,
                        ),
                      ),
                    ),
                    Text(
                      '${hop.durationMs.toStringAsFixed(1)} ms',
                      style: UiType.tabularStyle(11.5, color: c.textMuted),
                    ),
                  ],
                ),
                const SizedBox(height: 4),
                Text(
                  '${hop.sourceId} → ${hop.targetId}',
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.tabularStyle(11.5, color: c.textMuted),
                ),
                const SizedBox(height: 6),
                LayoutBuilder(
                  builder: (context, constraints) => Stack(
                    children: [
                      Container(
                        height: 4,
                        width: constraints.maxWidth,
                        decoration: BoxDecoration(
                          color: c.borderHairline,
                          borderRadius: BorderRadius.circular(tokens.pill),
                        ),
                      ),
                      Container(
                        height: 4,
                        width: math.max(8.0, constraints.maxWidth * fraction),
                        decoration: BoxDecoration(
                          color: hopColor,
                          borderRadius: BorderRadius.circular(tokens.pill),
                        ),
                      ),
                    ],
                  ),
                ),
                if (hop.errorMessage != null &&
                    hop.errorMessage!.isNotEmpty) ...[
                  const SizedBox(height: 6),
                  Text(
                    hop.errorMessage!,
                    style: UiType.textStyle(12, color: c.error),
                  ),
                ],
              ],
            ),
          ),
        );
      },
    );
  }

  Widget _buildCodeBox({
    required String title,
    required String language,
    required String code,
  }) {
    final text = code.trim().isEmpty ? '{}' : code;
    return LayoutBuilder(
      builder: (context, constraints) => UiCodeFeatureBlock(
        title: title,
        language: language,
        code: text,
        maxHeight: constraints.hasBoundedHeight
            ? math.max(120, constraints.maxHeight - 16)
            : 360,
      ),
    );
  }

  Widget _buildSourceView(UiColors c, BrainElementInspection info) {
    final code = info.effectiveSourceCode.trim();
    if (code.isEmpty) {
      return Center(
        child: Text(
          'No .cs or .feature source attached for ${info.elementId}.',
          textAlign: TextAlign.center,
          style: UiType.textStyle(12.5, color: c.textMuted),
        ),
      );
    }

    return LayoutBuilder(
      builder: (context, constraints) => UiCodeFeatureBlock(
        title: info.sourceFilePath.isNotEmpty
            ? info.sourceFilePath
            : '${info.elementId}.${info.effectiveSourceLanguage}',
        language: info.effectiveSourceLanguage,
        code: code,
        maxHeight: constraints.hasBoundedHeight
            ? math.max(120, constraints.maxHeight - 16)
            : 360,
      ),
    );
  }
}
