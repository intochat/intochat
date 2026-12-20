part of 'call_stage_view.dart';

extension _CallStageViewLayout on _CallStageViewState {
  Widget _buildStageScaffoldBody(
    UiColors c,
    UiTokens tokens,
    BoxConstraints constraints, {
    required bool showInoBadge,
    required bool showInoWaitingBanner,
    required String? warningText,
    required FriendlyError? statusError,
    required bool isVideoStage,
    required List<CallCaptionEntry> captions,
    required List<CallToolActivity> activeTools,
    required String? takeoverTarget,
  }) {
    final wideForRail =
        constraints.hasBoundedWidth && constraints.maxWidth >= 600;
    final railWidth = constraints.hasBoundedWidth && constraints.maxWidth >= 820
        ? 300.0
        : 230.0;
    final compactHeight =
        constraints.hasBoundedHeight &&
        constraints.maxHeight < (_showTranscript && !wideForRail ? 480 : 380);
    final compactWidth =
        constraints.hasBoundedWidth && constraints.maxWidth < 460;

    final statusStrip =
        (showInoBadge ||
            showInoWaitingBanner ||
            _session.isReconnecting ||
            !_session.canPlaybackAudio ||
            warningText != null)
        ? Padding(
            padding: const EdgeInsets.fromLTRB(16, 6, 16, 0),
            child: Wrap(
              spacing: 8,
              runSpacing: 6,
              alignment: WrapAlignment.center,
              crossAxisAlignment: WrapCrossAlignment.center,
              children: [
                if (showInoBadge) _buildInoStateBadge(c),
                if (showInoWaitingBanner)
                  _buildInoWaitingBanner(c, failed: false),
                if (_session.isReconnecting) _buildReconnectingPill(c),
                if (!_session.canPlaybackAudio) _buildAudioUnlockButton(c),
                if (warningText != null) _buildWarningPill(c, warningText),
              ],
            ),
          )
        : null;

    final stageWidget = _buildPrimaryStage(c);
    final stageArea = _showTranscript
        ? (wideForRail
              ? Row(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    Expanded(
                      child: Padding(
                        padding: const EdgeInsets.fromLTRB(16, 12, 12, 10),
                        child: stageWidget,
                      ),
                    ),
                    SizedBox(
                      width: railWidth,
                      child: _TranscriptRail(
                        captions: captions,
                        tools: activeTools,
                        onClose: () =>
                            _updateState(() => _showTranscript = false),
                      ),
                    ),
                  ],
                )
              : Column(
                  children: [
                    Expanded(
                      child: Padding(
                        padding: const EdgeInsets.fromLTRB(16, 10, 16, 8),
                        child: stageWidget,
                      ),
                    ),
                    SizedBox(
                      height: 132,
                      child: _TranscriptRail(
                        captions: captions,
                        tools: activeTools,
                        compact: true,
                        onClose: () =>
                            _updateState(() => _showTranscript = false),
                      ),
                    ),
                  ],
                ))
        : Padding(
            padding: const EdgeInsets.fromLTRB(16, 12, 16, 10),
            child: stageWidget,
          );

    final errorBanner = statusError != null
        ? FriendlyErrorBanner(
            key: const ValueKey('video-call-error-banner'),
            error: statusError,
            margin: const EdgeInsets.fromLTRB(20, 8, 20, 0),
            detailsTitle: 'Call diagnostics',
            onDismiss: () {
              if (_inviteError != null) {
                _updateState(() => _inviteError = null);
              }
              _session.clearError();
              _devices.clearError();
            },
          )
        : null;

    final bodyChildren = <Widget>[
      _buildTopBar(c, compactWidth: compactWidth),
      if (takeoverTarget != null) _buildTakeoverRibbon(c, takeoverTarget),
      if (_session.isConnecting)
        LinearProgressIndicator(
          minHeight: 2,
          color: c.accent,
          backgroundColor: c.surfaceCard,
        ),
      ?statusStrip,
      ?errorBanner,
      if (compactHeight)
        SizedBox(height: _showTranscript ? 260 : 156, child: stageArea)
      else
        Expanded(child: stageArea),
      if (activeTools.any((t) => t.status == 'running'))
        _buildLiveRunningToolIndicator(c, activeTools),
      _buildCaptionBar(
        c,
        captions,
        reserveHeight: !compactHeight && !isVideoStage,
      ),
      _buildControlDock(c, tokens),
    ];

    final body = compactHeight
        ? SingleChildScrollView(
            child: Column(
              mainAxisSize: MainAxisSize.min,
              children: bodyChildren,
            ),
          )
        : Column(children: bodyChildren);

    return Stack(
      children: [
        body,
        if (_openMenu != _DeviceMenuKind.none) ...[
          Positioned.fill(
            child: GestureDetector(
              behavior: HitTestBehavior.translucent,
              onTap: () => _updateState(() => _openMenu = _DeviceMenuKind.none),
            ),
          ),
          Positioned(
            left: 20,
            right: 20,
            bottom: 84,
            child: Center(
              child: UiFadeThroughTransition(
                contentKey: _openMenu.name,
                child: _buildInlineDevicePanel(c),
              ),
            ),
          ),
        ],
      ],
    );
  }

  Widget _buildPrimaryStage(UiColors c) {
    if (_session is LiveKitCallController) {
      final lk = _session as LiveKitCallController;
      final activeShare = lk.activeScreenShare;
      if (activeShare != null) {
        return AnimatedBuilder(
          animation: lk,
          builder: (context, _) => ScreenCollabStage(
            controller: lk,
            sharer: activeShare.$1,
            track: activeShare.$2,
          ),
        );
      }
    }
    if (_session.preferredSurfaceMode == CallSurfaceMode.videoStage) {
      return _buildVideoStage(
        c,
        _session.localParticipant,
        _session.remoteParticipants,
      );
    }
    return AnimatedBuilder(
      animation: _session,
      builder: (context, _) => _AudioOrbStage(
        title: _resolvedTitle,
        includeIno: _wantsIno,
        phase: _session.inoPhase,
        isConnected: _session.isConnected,
        isConnecting: _session.isConnecting,
        errorDetail: _session.inoError ?? _session.error,
        onSwitchModel: widget.onSwitchModel,
        onRetry:
            widget.onRetry ??
            (_session is TalkCallSessionController
                ? () => unawaited(
                    (_session as TalkCallSessionController).reconnect(),
                  )
                : null),
        audioLevel: math.max(
          _session.localAudioLevel,
          _session.remoteAudioLevel,
        ),
        elapsedMs: _currentElapsed.inMilliseconds,
        onInterrupt:
            ((_session.inoPhase == CallAgentPhase.speaking ||
                    _session.inoPhase == CallAgentPhase.thinking) &&
                _session.capabilities.canInterrupt)
            ? () => unawaited(_session.sendInterrupt())
            : null,
      ),
    );
  }

  Widget _buildVideoStage(
    UiColors c,
    LocalParticipant? local,
    List<RemoteParticipant> remotes,
  ) {
    if (remotes.isEmpty && local == null) {
      return Center(
        key: const ValueKey('call-video-stage'),
        child: FittedBox(
          fit: BoxFit.scaleDown,
          child: Padding(
            padding: const EdgeInsets.all(8),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              children: [
                Container(
                  width: 72,
                  height: 72,
                  decoration: BoxDecoration(
                    color: c.surfaceCard,
                    shape: BoxShape.circle,
                    border: Border.all(color: c.borderHairline),
                  ),
                  child: Icon(LucideIcons.video, color: c.accent, size: 30),
                ),
                const SizedBox(height: 14),
                Text(
                  _session.isConnecting
                      ? 'Joining call…'
                      : 'Waiting for others to join',
                  style: UiType.textStyle(14, color: c.textMuted),
                ),
              ],
            ),
          ),
        ),
      );
    }

    if (remotes.isEmpty && local != null) {
      return KeyedSubtree(
        key: const ValueKey('call-video-stage'),
        child: _ParticipantCard(participant: local, mirror: true),
      );
    }

    if (remotes.length == 1 && local != null) {
      return LayoutBuilder(
        key: const ValueKey('call-video-stage'),
        builder: (context, constraints) {
          final showPip =
              constraints.maxWidth >= 220 && constraints.maxHeight >= 110;
          final pipWidth = (constraints.maxWidth * 0.28).clamp(96.0, 200.0);
          final pipHeight = (constraints.maxHeight * 0.28).clamp(68.0, 136.0);
          return Stack(
            children: [
              Positioned.fill(
                child: _ParticipantCard(participant: remotes.first),
              ),
              if (showPip)
                Positioned(
                  right: 16,
                  bottom: 16,
                  width: pipWidth,
                  height: pipHeight,
                  child: _ParticipantCard(
                    participant: local,
                    mirror: true,
                    compact: true,
                  ),
                ),
            ],
          );
        },
      );
    }

    final participants = _session.allParticipants
        .where((p) => roleOf(p) == CallParticipantRole.human)
        .toList();
    final crossAxisCount = participants.length <= 4 ? 2 : 3;
    return GridView.builder(
      key: const ValueKey('call-video-stage'),
      gridDelegate: SliverGridDelegateWithFixedCrossAxisCount(
        crossAxisCount: crossAxisCount,
        crossAxisSpacing: 12,
        mainAxisSpacing: 12,
        childAspectRatio: 16 / 10,
      ),
      itemCount: participants.length,
      itemBuilder: (context, index) {
        final p = participants[index];
        return _ParticipantCard(participant: p, mirror: p is LocalParticipant);
      },
    );
  }
}
