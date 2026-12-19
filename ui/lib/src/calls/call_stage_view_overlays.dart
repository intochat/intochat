part of 'call_stage_view.dart';

extension _CallStageViewOverlays on _CallStageViewState {
  Widget _buildLiveRunningToolIndicator(
    UiColors c,
    List<CallToolActivity> tools,
  ) {
    final running = tools.lastWhere(
      (t) => t.status == 'running',
      orElse: () => tools.last,
    );
    return Padding(
      padding: const EdgeInsets.fromLTRB(16, 0, 16, 6),
      child: Center(
        child: Container(
          key: const ValueKey('ino-tool-chips'),
          padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 4),
          decoration: BoxDecoration(
            color: c.surfaceCard,
            borderRadius: BorderRadius.circular(UiRadius.pill),
            border: Border.all(color: c.accent.withValues(alpha: 0.45)),
          ),
          child: Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              Icon(LucideIcons.loaderCircle, size: 12, color: c.accent),
              const SizedBox(width: 6),
              ConstrainedBox(
                constraints: const BoxConstraints(maxWidth: 240),
                child: Text(
                  running.label,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(
                    11.5,
                    color: c.textStrong,
                    weight: FontWeight.w500,
                  ),
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }

  Widget _buildCaptionBar(
    UiColors c,
    List<CallCaptionEntry> captions, {
    required bool reserveHeight,
  }) {
    if (captions.isEmpty) {
      return reserveHeight
          ? const SizedBox(height: 52)
          : const SizedBox.shrink();
    }
    final latest = captions.last;
    return Padding(
      padding: const EdgeInsets.fromLTRB(16, 0, 16, 8),
      child: Center(
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 560),
          child: Container(
            key: const ValueKey('live-caption-bar'),
            padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 8),
            decoration: BoxDecoration(
              color: c.surfaceCard.withValues(alpha: 0.72),
              borderRadius: BorderRadius.circular(UiRadius.card),
              border: Border.all(
                color: c.borderHairline.withValues(alpha: 0.7),
              ),
            ),
            child: RichText(
              textAlign: TextAlign.center,
              maxLines: 2,
              overflow: TextOverflow.ellipsis,
              text: TextSpan(
                children: [
                  TextSpan(
                    text: '${latest.speaker}  ',
                    style: UiType.textStyle(
                      12.5,
                      color: latest.speaker == 'You' ? c.textMuted : c.accent,
                      weight: FontWeight.w600,
                      height: 1.4,
                    ),
                  ),
                  TextSpan(
                    text: latest.text,
                    style: UiType.textStyle(
                      13,
                      color: latest.isFinal ? c.textStrong : c.textMuted,
                      height: 1.4,
                    ),
                  ),
                ],
              ),
            ),
          ),
        ),
      ),
    );
  }

  String? _resolveTakeoverTarget(List<CallToolActivity> activeTools) {
    final explicit = widget.activeControlLabel?.trim();
    if (explicit != null && explicit.isNotEmpty) return explicit;
    if (_session is TalkCallSessionController) {
      final talk = _session as TalkCallSessionController;
      if (talk.isScreenSharing) {
        final name = talk.screenShareSourceName?.trim();
        return (name != null && name.isNotEmpty) ? name : 'your screen';
      }
    }
    if (_session is LiveKitCallController) {
      final lk = _session as LiveKitCallController;
      if (lk.isScreenSharing) return 'your screen';
    }
    for (final tool in activeTools.reversed) {
      if (tool.status == 'running') {
        final label = tool.label.trim();
        if (label.isNotEmpty) return label;
      }
    }
    return null;
  }

  Widget _buildTakeoverRibbon(UiColors c, String target) {
    return Padding(
      padding: const EdgeInsets.fromLTRB(16, 4, 16, 4),
      child: Center(
        child: Container(
          key: const ValueKey('ino-takeover-ribbon'),
          padding: const EdgeInsets.fromLTRB(12, 6, 8, 6),
          decoration: BoxDecoration(
            color: _kVoiceStageTile.withValues(alpha: 0.86),
            borderRadius: BorderRadius.circular(999),
            border: Border.all(
              color: _kVoiceStagePrimaryOnDark.withValues(alpha: 0.4),
            ),
          ),
          child: Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              Container(
                width: 7,
                height: 7,
                decoration: BoxDecoration(
                  shape: BoxShape.circle,
                  color: _kVoiceStagePrimaryOnDark,
                ),
              ),
              const SizedBox(width: 8),
              Flexible(
                child: Text(
                  'Ino is editing $target · ',
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(
                    12,
                    color: Colors.white.withValues(alpha: 0.92),
                    weight: FontWeight.w500,
                  ),
                ),
              ),
              GestureDetector(
                key: const ValueKey('ino-takeover-button'),
                behavior: HitTestBehavior.opaque,
                onTap: () {
                  if (widget.onTakeOver != null) {
                    widget.onTakeOver!();
                  } else {
                    unawaited(_session.sendInterrupt());
                  }
                },
                child: MouseRegion(
                  cursor: SystemMouseCursors.click,
                  child: Padding(
                    padding: const EdgeInsets.symmetric(
                      horizontal: 4,
                      vertical: 2,
                    ),
                    child: Text(
                      'Take over',
                      style: UiType.textStyle(
                        12,
                        color: _kVoiceStagePrimaryOnDark,
                        weight: FontWeight.w600,
                      ),
                    ),
                  ),
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}
