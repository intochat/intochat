part of 'brain_inspector_drawer.dart';

extension _BrainInspectorDrawerViews on _BrainInspectorDrawerState {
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
