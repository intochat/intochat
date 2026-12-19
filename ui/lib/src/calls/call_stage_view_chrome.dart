part of 'call_stage_view.dart';

extension _CallStageViewChrome on _CallStageViewState {
  Widget _buildTopBar(UiColors c, {required bool compactWidth}) {
    final count = _session.allParticipants.length;
    final statusLabel = _session.isConnected
        ? (count > 0
              ? '${_formatDuration(_currentElapsed)} · $count in call'
              : _formatDuration(_currentElapsed))
        : 'Connecting…';

    return Padding(
      padding: const EdgeInsets.fromLTRB(16, 12, 16, 6),
      child: Row(
        children: [
          Expanded(
            child: Row(
              children: [
                Icon(
                  _session.isConnected
                      ? LucideIcons.radio
                      : LucideIcons.loaderCircle,
                  size: 15,
                  color: _session.isConnected ? c.done : c.working,
                ),
                const SizedBox(width: 8),
                Flexible(
                  flex: 2,
                  child: Text(
                    _resolvedTitle,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: UiType.textStyle(
                      15,
                      color: c.textStrong,
                      weight: FontWeight.w600,
                      letterSpacing: -0.2,
                    ),
                  ),
                ),
                const SizedBox(width: 8),
                Flexible(
                  child: Container(
                    padding: const EdgeInsets.symmetric(
                      horizontal: 8,
                      vertical: 3,
                    ),
                    decoration: BoxDecoration(
                      color: c.surfaceSunk,
                      borderRadius: BorderRadius.circular(UiRadius.pill),
                      border: Border.all(color: c.borderHairline),
                    ),
                    child: Text(
                      statusLabel,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: UiType.tabularStyle(12, color: c.textMuted),
                    ),
                  ),
                ),
              ],
            ),
          ),
          const SizedBox(width: 8),
          _TopActionPill(
            key: const ValueKey('call-transcript-toggle'),
            icon: LucideIcons.captions,
            label: compactWidth ? null : 'Transcript',
            tooltip: _showTranscript ? 'Hide transcript' : 'Show transcript',
            accent: _showTranscript ? c.accent : null,
            onTap: () => _updateState(() => _showTranscript = !_showTranscript),
          ),
          if (_session.capabilities.canInvite && widget.api != null) ...[
            const SizedBox(width: 6),
            _TopActionPill(
              key: const ValueKey('call-copy-invite-link'),
              icon: _copiedInvite ? LucideIcons.check : LucideIcons.link,
              label: compactWidth
                  ? null
                  : (_copiedInvite ? 'Copied' : 'Copy Call Link'),
              tooltip: _copiedInvite
                  ? 'Call link copied'
                  : 'Copy shareable call link',
              accent: _copiedInvite ? c.done : null,
              onTap: _session.roomId != null ? _copyInviteLink : null,
            ),
          ],
          if (widget.onMinimize != null) ...[
            const SizedBox(width: 6),
            _TopActionPill(
              icon: LucideIcons.minimize2,
              label: 'Minimize',
              tooltip: 'Minimize call',
              onTap: widget.onMinimize,
            ),
          ],
        ],
      ),
    );
  }

  Widget _buildInoWaitingBanner(UiColors c, {required bool failed}) {
    final tone = failed ? c.error : c.working;
    final icon = failed ? LucideIcons.triangleAlert : LucideIcons.loaderCircle;
    final text = failed
        ? 'Ino failed to join this call.'
        : 'Waiting for Ino to join…';
    return ConstrainedBox(
      constraints: const BoxConstraints(maxWidth: 480),
      child: Container(
        key: const ValueKey('ino-waiting-banner'),
        padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 6),
        decoration: BoxDecoration(
          color: tone.withValues(alpha: 0.14),
          borderRadius: BorderRadius.circular(UiRadius.pill),
          border: Border.all(color: tone.withValues(alpha: 0.45)),
        ),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            Icon(icon, size: 13, color: tone),
            const SizedBox(width: 6),
            Flexible(
              child: Text(
                text,
                maxLines: 2,
                softWrap: true,
                overflow: TextOverflow.ellipsis,
                style: UiType.textStyle(
                  12,
                  color: c.textStrong,
                  weight: FontWeight.w500,
                ),
              ),
            ),
          ],
        ),
      ),
    );
  }

  Widget _buildReconnectingPill(UiColors c) {
    return Container(
      key: const ValueKey('call-reconnecting-banner'),
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 5),
      decoration: BoxDecoration(
        color: c.working.withValues(alpha: 0.16),
        borderRadius: BorderRadius.circular(UiRadius.pill),
        border: Border.all(color: c.working.withValues(alpha: 0.5)),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          Icon(LucideIcons.refreshCw, size: 13, color: c.working),
          const SizedBox(width: 6),
          Text(
            'Reconnecting…',
            style: UiType.textStyle(
              12,
              color: c.textStrong,
              weight: FontWeight.w600,
            ),
          ),
        ],
      ),
    );
  }

  Widget _buildInoStateBadge(UiColors c) {
    final rawState = _session.inoState ?? 'listening';
    final (label, color, icon) = switch (rawState) {
      'thinking' => ('Ino · Thinking', c.working, LucideIcons.sparkles),
      'speaking' => ('Ino · Speaking', c.accent, LucideIcons.audioLines),
      _ => ('Ino · Listening', c.done, LucideIcons.ear),
    };
    return Container(
      key: const ValueKey('ino-state-badge'),
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 5),
      decoration: BoxDecoration(
        color: color.withValues(alpha: 0.16),
        borderRadius: BorderRadius.circular(UiRadius.pill),
        border: Border.all(color: color.withValues(alpha: 0.5)),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          Icon(icon, size: 13, color: color),
          const SizedBox(width: 6),
          Text(
            label,
            style: UiType.textStyle(
              12,
              color: c.textStrong,
              weight: FontWeight.w600,
            ),
          ),
        ],
      ),
    );
  }

  Widget _buildAudioUnlockButton(UiColors c) {
    return UiMixButton.preset(
      key: const ValueKey('audio-unlock-cta'),
      label: 'Enable Audio',
      iconData: LucideIcons.volume2,
      style: UiMixButtonStyle.secondary,
      compact: true,
      onPressed: () => unawaited(_session.enableAudioPlayback()),
    );
  }

  Widget _buildWarningPill(UiColors c, String message) {
    return ConstrainedBox(
      constraints: const BoxConstraints(maxWidth: 560),
      child: Container(
        key: const ValueKey('ino-warning-pill'),
        padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 7),
        decoration: BoxDecoration(
          color: c.working.withValues(alpha: 0.14),
          borderRadius: BorderRadius.circular(UiRadius.input),
          border: Border.all(color: c.working.withValues(alpha: 0.45)),
        ),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Padding(
              padding: const EdgeInsets.only(top: 2),
              child: Icon(
                LucideIcons.triangleAlert,
                size: 13,
                color: c.working,
              ),
            ),
            const SizedBox(width: 8),
            Flexible(
              child: Text(
                message,
                maxLines: 4,
                softWrap: true,
                overflow: TextOverflow.ellipsis,
                style: UiType.textStyle(12, color: c.textStrong, height: 1.35),
              ),
            ),
          ],
        ),
      ),
    );
  }
}
