part of 'conversation_patterns.dart';

class _GiReceiptMicroPill extends StatefulWidget {
  const _GiReceiptMicroPill({required this.receipt});

  final UiGiTurnReceipt receipt;

  @override
  State<_GiReceiptMicroPill> createState() => _GiReceiptMicroPillState();
}

class _GiReceiptMicroPillState extends State<_GiReceiptMicroPill> {
  final OverlayPortalController _portal = OverlayPortalController();
  final LayerLink _link = LayerLink();

  static String _formatLatencyMs(double ms) {
    if (ms <= 0) return '0';
    if (ms == ms.roundToDouble()) return '${ms.round()}';
    return ms.toStringAsFixed(1);
  }

  static String? _routeLabel(UiGiTurnReceipt r) {
    final head = r.activeVennHeadId?.trim();
    final route = r.selectedRoute.trim();
    final hasHead = head != null && head.isNotEmpty;
    final hasRoute = route.isNotEmpty && route != 'none';
    if (hasHead && hasRoute) return '$head -> $route';
    if (hasHead) return head;
    if (hasRoute) return route;
    return null;
  }

  (IconData, Color, Color) _outcomeStyle(UiColors c, String status) {
    return switch (status.trim().toLowerCase()) {
      'positive' => (LucideIcons.circleCheck, c.done, c.doneBg),
      'negative' => (LucideIcons.circleAlert, c.error, c.errorBg),
      _ => (LucideIcons.circleDashed, c.textMuted, c.surfaceCard),
    };
  }

  Widget _buildPopover(BuildContext context) {
    final c = UiColors.of(context);
    final r = widget.receipt;
    final pathLabel = r.usedSystemOneFastPath ? 'System-1' : 'System-2';
    final pathIcon = r.usedSystemOneFastPath
        ? LucideIcons.zap
        : LucideIcons.cpu;
    final pathColor = r.usedSystemOneFastPath ? c.done : c.accent;
    final pathBg = r.usedSystemOneFastPath ? c.doneBg : c.accentTint;
    final routeSummary = _routeLabel(r);
    final latencyText = '${_formatLatencyMs(r.gateLatencyMs)} ms';
    final zettelLabel =
        '${r.wokenZettelCount} ${r.wokenZettelCount == 1 ? 'Zettel' : 'Zettels'}';
    final offloadLabel = '${r.estimatedTokensOffloaded} tokens offloaded';
    final outcomeStatus = r.outcomeStatus.trim().isEmpty
        ? 'Pending'
        : r.outcomeStatus.trim();
    final (outcomeIcon, outcomeFg, outcomeBg) = _outcomeStyle(c, outcomeStatus);
    final hasTurnKey = r.turnId.isNotEmpty;

    return Stack(
      children: [
        Positioned.fill(
          child: GestureDetector(
            behavior: HitTestBehavior.translucent,
            onTap: _portal.hide,
          ),
        ),
        CompositedTransformFollower(
          link: _link,
          showWhenUnlinked: false,
          targetAnchor: Alignment.topRight,
          followerAnchor: Alignment.bottomRight,
          offset: const Offset(0, -6),
          child: Material(
            color: Colors.transparent,
            child: ConstrainedBox(
              constraints: const BoxConstraints(maxWidth: 420),
              child: Container(
                key: hasTurnKey
                    ? ValueKey('gi-receipt-details:${r.turnId}')
                    : null,
                padding: const EdgeInsets.all(12),
                decoration: BoxDecoration(
                  color: c.surfaceElevated,
                  borderRadius: BorderRadius.circular(UiRadius.sm),
                  border: Border.all(color: c.borderHairline),
                ),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    Wrap(
                      spacing: 8,
                      runSpacing: 4,
                      crossAxisAlignment: WrapCrossAlignment.center,
                      children: [
                        Container(
                          padding: const EdgeInsets.symmetric(
                            horizontal: 6,
                            vertical: 2,
                          ),
                          decoration: BoxDecoration(
                            color: pathBg,
                            borderRadius: BorderRadius.circular(UiRadius.xs),
                            border: Border.all(
                              color: pathColor.withValues(alpha: 0.28),
                            ),
                          ),
                          child: Row(
                            mainAxisSize: MainAxisSize.min,
                            children: [
                              Icon(pathIcon, size: 11, color: pathColor),
                              const SizedBox(width: 4),
                              Text(
                                pathLabel,
                                style: UiType.tabularStyle(
                                  11.5,
                                  weight: FontWeight.w600,
                                  color: pathColor,
                                ),
                              ),
                            ],
                          ),
                        ),
                        if (routeSummary != null)
                          Text(
                            routeSummary,
                            maxLines: 1,
                            overflow: TextOverflow.ellipsis,
                            style: UiType.tabularStyle(
                              11.5,
                              weight: FontWeight.w500,
                              color: c.textBody,
                            ),
                          ),
                        Text(
                          zettelLabel,
                          style: UiType.tabularStyle(11.5, color: c.textMuted),
                        ),
                        Text(
                          latencyText,
                          style: UiType.tabularStyle(11.5, color: c.textMuted),
                        ),
                        Text(
                          offloadLabel,
                          style: UiType.tabularStyle(11.5, color: c.textMuted),
                        ),
                        Container(
                          padding: const EdgeInsets.symmetric(
                            horizontal: 6,
                            vertical: 2,
                          ),
                          decoration: BoxDecoration(
                            color: outcomeBg,
                            borderRadius: BorderRadius.circular(UiRadius.xs),
                            border: Border.all(color: c.borderHairline),
                          ),
                          child: Row(
                            mainAxisSize: MainAxisSize.min,
                            children: [
                              Icon(outcomeIcon, size: 11, color: outcomeFg),
                              const SizedBox(width: 4),
                              Text(
                                outcomeStatus,
                                style: UiType.tabularStyle(
                                  11.5,
                                  weight: FontWeight.w500,
                                  color: outcomeFg,
                                ),
                              ),
                            ],
                          ),
                        ),
                        if (r.triggeredRecompile)
                          Container(
                            key: hasTurnKey
                                ? ValueKey('gi-receipt-recompile:${r.turnId}')
                                : null,
                            padding: const EdgeInsets.symmetric(
                              horizontal: 6,
                              vertical: 2,
                            ),
                            decoration: BoxDecoration(
                              color: c.accentTint,
                              borderRadius: BorderRadius.circular(UiRadius.xs),
                              border: Border.all(
                                color: c.accent.withValues(alpha: 0.35),
                              ),
                            ),
                            child: Row(
                              mainAxisSize: MainAxisSize.min,
                              children: [
                                Icon(
                                  LucideIcons.refreshCw,
                                  size: 10.5,
                                  color: c.accent,
                                ),
                                const SizedBox(width: 4),
                                Text(
                                  'v${r.autoCompileVersion}',
                                  style: UiType.tabularStyle(
                                    11.5,
                                    weight: FontWeight.w600,
                                    color: c.accent,
                                  ),
                                ),
                              ],
                            ),
                          ),
                      ],
                    ),
                    const SizedBox(height: 8),
                    Container(height: 1, color: c.borderHairline),
                    const SizedBox(height: 8),
                    _GiDetailRow(
                      label: 'Execution',
                      value:
                          '${r.executionPath} · Gate: ${r.decisionGateMode} · '
                          'Confidence: ${(r.confidence * 100).clamp(0, 100).toStringAsFixed(0)}%',
                    ),
                    const SizedBox(height: 4),
                    _GiDetailRow(
                      label: 'Policy',
                      value:
                          'Head: ${r.activeVennHeadId?.trim().isNotEmpty == true ? r.activeVennHeadId!.trim() : 'none'} · '
                          'Route: ${r.selectedRoute}',
                    ),
                    if (r.triggeredRecompile) ...[
                      const SizedBox(height: 4),
                      _GiDetailRow(
                        label: 'Compiler',
                        value: 'Recompiled (v${r.autoCompileVersion})',
                      ),
                    ],
                    if (r.turnId.isNotEmpty) ...[
                      const SizedBox(height: 4),
                      _GiDetailRow(label: 'Turn', value: r.turnId),
                    ],
                    if (r.wokenZettelIds.isNotEmpty) ...[
                      const SizedBox(height: 8),
                      _GiIdGroup(
                        label: 'Woken Zettels',
                        ids: r.wokenZettelIds,
                        icon: LucideIcons.layers,
                      ),
                    ],
                    if (r.storedEntityIds.isNotEmpty) ...[
                      const SizedBox(height: 8),
                      _GiIdGroup(
                        label: 'Stored Entities',
                        ids: r.storedEntityIds,
                        icon: LucideIcons.database,
                      ),
                    ],
                    if (r.activeSkillIds.isNotEmpty) ...[
                      const SizedBox(height: 8),
                      _GiIdGroup(
                        label: 'Active Skills',
                        ids: r.activeSkillIds,
                        icon: LucideIcons.sparkles,
                      ),
                    ],
                  ],
                ),
              ),
            ),
          ),
        ),
      ],
    );
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final r = widget.receipt;
    final pathLabel = r.usedSystemOneFastPath ? 'S1' : 'S2';
    final pathIcon = r.usedSystemOneFastPath
        ? LucideIcons.zap
        : LucideIcons.cpu;
    final pillFg = r.usedSystemOneFastPath ? c.done : c.textBody;
    final pillBg = r.usedSystemOneFastPath ? c.doneBg : c.surfaceElevated;
    final pillBorder = r.usedSystemOneFastPath
        ? c.done.withValues(alpha: 0.35)
        : c.borderStrong;
    final hasTurnKey = r.turnId.isNotEmpty;

    return CompositedTransformTarget(
      link: _link,
      child: OverlayPortal(
        controller: _portal,
        overlayChildBuilder: _buildPopover,
        child: Semantics(
          button: true,
          expanded: _portal.isShowing,
          label:
              'GI Receipt ${r.usedSystemOneFastPath ? 'System-1' : 'System-2'}',
          child: MouseRegion(
            cursor: SystemMouseCursors.click,
            child: GestureDetector(
              key: hasTurnKey
                  ? ValueKey('gi-receipt-toggle:${r.turnId}')
                  : null,
              behavior: HitTestBehavior.opaque,
              onTap: _portal.toggle,
              child: Container(
                key: hasTurnKey ? ValueKey('gi-receipt:${r.turnId}') : null,
                padding: const EdgeInsets.symmetric(horizontal: 7, vertical: 2.5),
                decoration: BoxDecoration(
                  color: pillBg,
                  borderRadius: BorderRadius.circular(UiRadius.pill),
                  border: Border.all(color: pillBorder),
                ),
                child: Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    Icon(pathIcon, size: 11, color: pillFg),
                    const SizedBox(width: 3.5),
                    Text(
                      pathLabel,
                      style: UiType.tabularStyle(
                        11,
                        weight: FontWeight.w600,
                        color: pillFg,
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
  }
}
