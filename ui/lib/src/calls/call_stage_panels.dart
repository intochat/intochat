part of 'call_stage_view.dart';

class _AudioOrbStage extends StatelessWidget {
  const _AudioOrbStage({
    required this.title,
    required this.includeIno,
    required this.phase,
    required this.isConnected,
    required this.isConnecting,
    required this.audioLevel,
    required this.elapsedMs,
    this.onInterrupt,
    this.errorDetail,
    this.onSwitchModel,
    this.onRetry,
  });

  final String title;
  final bool includeIno;
  final CallAgentPhase phase;
  final bool isConnected;
  final bool isConnecting;
  final double audioLevel;
  final int elapsedMs;
  final VoidCallback? onInterrupt;
  final String? errorDetail;
  final VoidCallback? onSwitchModel;
  final VoidCallback? onRetry;

  String get _phaseCaption {
    if (isConnecting) return 'Connecting…';
    if (!includeIno) {
      return isConnected
          ? 'Voice call connected'
          : 'Waiting for others to join';
    }
    return switch (phase) {
      CallAgentPhase.connecting => 'Connecting…',
      CallAgentPhase.waiting => 'Waiting for Ino…',
      CallAgentPhase.listening => 'Listening',
      CallAgentPhase.thinking => 'Thinking',
      CallAgentPhase.speaking =>
        onInterrupt != null ? 'Speaking · Tap to interrupt' : 'Speaking',
      CallAgentPhase.failed => 'Ino unavailable',
    };
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final level = audioLevel.clamp(0.0, 1.0);
    final phaseColor = switch (phase) {
      CallAgentPhase.speaking => c.accent,
      CallAgentPhase.thinking => c.working,
      CallAgentPhase.failed => c.error,
      _ => c.done,
    };
    final lottieAsset = switch (phase) {
      CallAgentPhase.speaking => 'assets/lottie/ino_speaking.json',
      CallAgentPhase.thinking => 'assets/lottie/ino_thinking.json',
      _ => 'assets/lottie/ino_listening.json',
    };
    final fallbackIconName = switch (phase) {
      CallAgentPhase.speaking => 'audioLines',
      CallAgentPhase.thinking => 'sparkles',
      CallAgentPhase.failed => 'triangleAlert',
      _ => 'messagesSquare',
    };

    final isFailed = phase == CallAgentPhase.failed;
    final hasQuotaError =
        errorDetail != null &&
        (errorDetail!.contains('402') ||
            errorDetail!.toLowerCase().contains('credit') ||
            errorDetail!.toLowerCase().contains('quota') ||
            errorDetail!.toLowerCase().contains('unavailable'));

    return Center(
      key: const ValueKey('call-audio-stage'),
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 440),
        child: Container(
          key: const ValueKey('call-floating-card'),
          margin: const EdgeInsets.symmetric(horizontal: 20, vertical: 12),
          padding: const EdgeInsets.symmetric(horizontal: 24, vertical: 22),
          decoration: BoxDecoration(
            color: c.surfaceCard,
            borderRadius: BorderRadius.circular(24),
            border: Border.all(
              color: isFailed
                  ? c.error.withValues(alpha: 0.45)
                  : c.borderHairline,
            ),
            boxShadow: UiShadows.lg(c),
          ),
          child: FittedBox(
            fit: BoxFit.scaleDown,
            child: Column(
              mainAxisSize: MainAxisSize.min,
              children: [
                GestureDetector(
                  key: const ValueKey('call-orb-tap-target'),
                  behavior: HitTestBehavior.opaque,
                  onTap: onInterrupt,
                  child: MouseRegion(
                    cursor: onInterrupt != null
                        ? SystemMouseCursors.click
                        : MouseCursor.defer,
                    child: DecoratedBox(
                      decoration: BoxDecoration(
                        shape: BoxShape.circle,
                        boxShadow: [
                          BoxShadow(
                            color: phaseColor.withValues(
                              alpha: 0.16 + level * 0.2,
                            ),
                            spreadRadius: 4 + level * 10,
                            blurRadius: 16,
                          ),
                        ],
                      ),
                      child: includeIno
                          ? Container(
                              width: 80,
                              height: 80,
                              decoration: BoxDecoration(
                                color: c.surfaceInk,
                                shape: BoxShape.circle,
                                border: Border.all(
                                  color: phaseColor.withValues(alpha: 0.75),
                                  width: 1.5,
                                ),
                              ),
                              alignment: Alignment.center,
                              child: UiLottie(
                                asset: lottieAsset,
                                width: 52,
                                height: 52,
                                fallbackIcon: fallbackIconName,
                                fallbackColor: c.onInk,
                              ),
                            )
                          : Container(
                              width: 80,
                              height: 80,
                              decoration: BoxDecoration(
                                color: c.surfaceSunk,
                                shape: BoxShape.circle,
                                border: Border.all(color: phaseColor, width: 1.5),
                              ),
                              alignment: Alignment.center,
                              child: Text(
                                title.isNotEmpty ? title[0].toUpperCase() : '?',
                                style: UiType.displayStyle(
                                  28,
                                  color: c.textStrong,
                                  weight: FontWeight.w600,
                                ),
                              ),
                            ),
                    ),
                  ),
                ),
                const SizedBox(height: 14),
                Text(
                  title,
                  style: UiType.textStyle(
                    15,
                    weight: FontWeight.w600,
                    color: c.textStrong,
                  ),
                ),
                const SizedBox(height: 4),
                Text(
                  _phaseCaption,
                  style: UiType.textStyle(
                    13,
                    weight: FontWeight.w500,
                    color: isFailed
                        ? c.error
                        : (phase == CallAgentPhase.speaking
                              ? c.accent
                              : c.textMuted),
                  ),
                ),
                if (isFailed) ...[
                  const SizedBox(height: 10),
                  SizedBox(
                    width: 340,
                    child: Text(
                      hasQuotaError
                          ? 'Your current model returned an account/quota error (HTTP 402). Switch to Free Spark or a local model, or retry.'
                          : (errorDetail ?? 'Voice session interrupted.'),
                      textAlign: TextAlign.center,
                      maxLines: 3,
                      overflow: TextOverflow.ellipsis,
                      style: UiType.textStyle(12, color: c.textMuted),
                    ),
                  ),
                  const SizedBox(height: 14),
                  Wrap(
                    spacing: 8,
                    runSpacing: 8,
                    alignment: WrapAlignment.center,
                    children: [
                      if (onSwitchModel != null)
                        UiMixButton.preset(
                          key: const ValueKey('call-recovery-switch-model-btn'),
                          label: 'Switch Model',
                          iconData: LucideIcons.sparkles,
                          style: UiMixButtonStyle.primary,
                          compact: true,
                          onPressed: onSwitchModel,
                        ),
                      if (onRetry != null)
                        UiMixButton.preset(
                          key: const ValueKey('call-recovery-retry-btn'),
                          label: 'Retry',
                          iconData: LucideIcons.refreshCw,
                          style: UiMixButtonStyle.secondary,
                          compact: true,
                          onPressed: onRetry,
                        ),
                    ],
                  ),
                ] else ...[
                  const SizedBox(height: 14),
                  SizedBox(
                    height: 36,
                    child: Row(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        for (var i = 0; i < 14; i++)
                          Container(
                            width: 4,
                            margin: const EdgeInsets.symmetric(horizontal: 2),
                            height:
                                6 +
                                28 *
                                    (0.12 + level) *
                                    (0.5 +
                                            0.5 *
                                                math.sin(
                                                  elapsedMs / 140 + i * 0.9,
                                                ))
                                        .abs(),
                            decoration: BoxDecoration(
                              color: phaseColor,
                              borderRadius: BorderRadius.circular(2),
                            ),
                          ),
                      ],
                    ),
                  ),
                ],
              ],
            ),
          ),
        ),
      ),
    );
  }
}

class _TranscriptRail extends StatelessWidget {
  const _TranscriptRail({
    required this.captions,
    required this.onClose,
    this.tools = const <CallToolActivity>[],
    this.compact = false,
  });

  final List<CallCaptionEntry> captions;
  final List<CallToolActivity> tools;
  final VoidCallback onClose;
  final bool compact;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final isEmpty = captions.isEmpty && tools.isEmpty;
    return Container(
      key: const ValueKey('call-transcript-rail'),
      decoration: BoxDecoration(
        color: c.surfaceCard,
        border: compact
            ? Border(top: BorderSide(color: c.borderHairline))
            : Border(left: BorderSide(color: c.borderHairline)),
      ),
      padding: const EdgeInsets.fromLTRB(14, 10, 10, 10),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            children: [
              Text(
                'TRANSCRIPT',
                style: UiType.textStyle(
                  11.5,
                  weight: FontWeight.w700,
                  color: c.textMuted,
                  letterSpacing: 0.6,
                ),
              ),
              const Spacer(),
              Tooltip(
                message: 'Close transcript',
                child: InkWell(
                  onTap: onClose,
                  borderRadius: BorderRadius.circular(UiRadius.sm),
                  child: Padding(
                    padding: const EdgeInsets.all(4),
                    child: Icon(LucideIcons.x, size: 14, color: c.textMuted),
                  ),
                ),
              ),
            ],
          ),
          const SizedBox(height: 6),
          Expanded(
            child: isEmpty
                ? Center(
                    child: Text(
                      'Live transcript will appear here.',
                      style: UiType.textStyle(12.5, color: c.textMuted),
                    ),
                  )
                : ListView(
                    children: [
                      for (var i = 0; i < captions.length; i++) ...[
                        if (i > 0) const SizedBox(height: 10),
                        Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Text(
                              captions[i].speaker,
                              style: UiType.textStyle(
                                11.5,
                                weight: FontWeight.w600,
                                color: captions[i].speaker == 'You'
                                    ? c.textMuted
                                    : c.accent,
                              ),
                            ),
                            const SizedBox(height: 2),
                            Text(
                              captions[i].text,
                              style: UiType.textStyle(
                                13,
                                color: captions[i].isFinal
                                    ? c.textStrong
                                    : c.textMuted,
                                height: 1.4,
                              ),
                            ),
                          ],
                        ),
                      ],
                      if (tools.isNotEmpty) ...[
                        if (captions.isNotEmpty) const SizedBox(height: 10),
                        for (final tool in tools)
                          Padding(
                            padding: const EdgeInsets.only(bottom: 4),
                            child: Row(
                              children: [
                                Icon(
                                  switch (tool.status) {
                                    'done' => LucideIcons.check,
                                    'failed' => LucideIcons.circleAlert,
                                    _ => LucideIcons.loaderCircle,
                                  },
                                  size: 12,
                                  color: switch (tool.status) {
                                    'done' => c.done,
                                    'failed' => c.error,
                                    _ => c.accent,
                                  },
                                ),
                                const SizedBox(width: 6),
                                Expanded(
                                  child: Text(
                                    tool.label,
                                    maxLines: 1,
                                    overflow: TextOverflow.ellipsis,
                                    style: UiType.textStyle(
                                      11.5,
                                      color: c.textMuted,
                                      weight: FontWeight.w500,
                                    ),
                                  ),
                                ),
                              ],
                            ),
                          ),
                      ],
                    ],
                  ),
          ),
        ],
      ),
    );
  }
}

class _ParticipantCard extends StatelessWidget {
  const _ParticipantCard({
    required this.participant,
    this.mirror = false,
    this.compact = false,
  });

  final Participant participant;
  final bool mirror;
  final bool compact;

  VideoTrack? _activeVideoTrack() {
    for (final pub in participant.videoTrackPublications) {
      if (pub.track is VideoTrack && !pub.muted) {
        return pub.track as VideoTrack;
      }
    }
    return null;
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final track = _activeVideoTrack();
    final label = participant.name.isNotEmpty
        ? participant.name
        : participant.identity;
    final speaking = participant.isSpeaking;
    final micMuted = isParticipantAudioMuted(participant);

    return AnimatedContainer(
      duration: UiMotionTokens.fast,
      decoration: BoxDecoration(
        color: c.surfaceCard,
        borderRadius: BorderRadius.circular(UiRadius.card),
        border: Border.all(
          color: speaking ? c.accent : c.borderHairline,
          width: speaking ? 2 : 1,
        ),
      ),
      clipBehavior: Clip.antiAlias,
      child: Stack(
        fit: StackFit.expand,
        children: [
          if (track != null)
            VideoTrackRenderer(
              track,
              fit: VideoViewFit.cover,
              mirrorMode: mirror
                  ? VideoViewMirrorMode.mirror
                  : VideoViewMirrorMode.off,
            )
          else
            Center(
              child: Container(
                width: compact ? 52 : 84,
                height: compact ? 52 : 84,
                decoration: BoxDecoration(
                  color: c.surfaceSunk,
                  shape: BoxShape.circle,
                  border: Border.all(
                    color: speaking ? c.accent : c.borderHairline,
                    width: speaking ? 2 : 1,
                  ),
                ),
                alignment: Alignment.center,
                child: Text(
                  label.isNotEmpty ? label[0].toUpperCase() : '?',
                  style: UiType.displayStyle(
                    compact ? 20 : 30,
                    color: c.textStrong,
                    weight: FontWeight.w600,
                  ),
                ),
              ),
            ),
          Positioned(
            left: 12,
            right: 12,
            bottom: 12,
            child: Align(
              alignment: Alignment.bottomLeft,
              child: Container(
                padding: const EdgeInsets.symmetric(
                  horizontal: 10,
                  vertical: 5,
                ),
                decoration: BoxDecoration(
                  color: c.surfacePage.withValues(alpha: 0.78),
                  borderRadius: BorderRadius.circular(UiRadius.sm),
                  border: Border.all(color: c.borderHairline),
                ),
                child: Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    if (micMuted) ...[
                      Icon(LucideIcons.micOff, color: c.error, size: 12),
                      const SizedBox(width: 6),
                    ],
                    Flexible(
                      child: Text(
                        label,
                        maxLines: 1,
                        style: UiType.textStyle(
                          12,
                          color: c.textStrong,
                          weight: FontWeight.w500,
                        ),
                        overflow: TextOverflow.ellipsis,
                      ),
                    ),
                  ],
                ),
              ),
            ),
          ),
        ],
      ),
    );
  }
}
