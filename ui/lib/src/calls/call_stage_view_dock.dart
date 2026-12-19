part of 'call_stage_view.dart';

extension _CallStageViewDock on _CallStageViewState {
  Widget _buildControlDock(UiColors c, UiTokens tokens) {
    final caps = _session.capabilities;
    final remoteHumanCount = _session.remoteParticipants
        .where((p) => roleOf(p) == CallParticipantRole.human)
        .length;
    final audience = resolveCallAudience(
      hasIno: _wantsIno || _session.isInoConnected,
      remoteHumanCount: remoteHumanCount,
    );
    final inoControl = resolveInoControl(
      audience: audience,
      isInoSpeaking: _session.inoPhase == CallAgentPhase.speaking,
      canAnswer: caps.canAnswer,
      canInterrupt: caps.canInterrupt,
      canPushToAsk: caps.canPushToAsk,
      pushToAskActive: _session.pushToAskActive,
      canSummonIno: _session.canSummonIno,
    );
    final showInterruptIno = inoControl is InterruptInoControl;
    final showAskIno = inoControl is PushToAskInoControl;
    final showSummonIno = inoControl is SummonInoControl;
    final canSelectSpeaker =
        caps.canSelectSpeaker && _devices.supportsSpeakerSelection;

    return Padding(
      padding: const EdgeInsets.fromLTRB(16, 4, 16, 16),
      child: Center(
        child: Container(
          padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
          decoration: BoxDecoration(
            color: _kVoiceStageTile.withValues(alpha: 0.92),
            borderRadius: BorderRadius.circular(999),
            border: Border.all(color: Colors.white.withValues(alpha: 0.1)),
            boxShadow: UiShadows.lg(c),
          ),
          child: Wrap(
            spacing: 10,
            runSpacing: 8,
            alignment: WrapAlignment.center,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              if (caps.canSelectMic)
                _SplitDeviceControl(
                  key: const ValueKey('call-mic-control'),
                  icon: _session.isMicEnabled
                      ? LucideIcons.mic
                      : LucideIcons.micOff,
                  label: _session.isMicEnabled ? 'Mic' : 'Muted',
                  active: _session.isMicEnabled,
                  menuOpen: _openMenu == _DeviceMenuKind.mic,
                  onToggle: _session.isConnected ? _session.toggleMic : null,
                  onOpenMenu: () => _toggleDeviceMenu(_DeviceMenuKind.mic),
                  menuTooltip: 'Switch Microphone',
                )
              else
                _CircularStageControl(
                  key: const ValueKey('call-mic-control'),
                  icon: _session.isMicEnabled
                      ? LucideIcons.mic
                      : LucideIcons.micOff,
                  tooltip: _session.isMicEnabled ? 'Mute mic' : 'Unmute mic',
                  active: _session.isMicEnabled,
                  onTap: _session.toggleMic,
                ),
              if (canSelectSpeaker)
                _SplitDeviceControl(
                  key: const ValueKey('call-speaker-control'),
                  icon: _session.isSpeakerMuted
                      ? LucideIcons.volumeX
                      : LucideIcons.volume2,
                  label: _session.isSpeakerMuted ? 'Spkr Off' : 'Speaker',
                  active: !_session.isSpeakerMuted,
                  menuOpen: _openMenu == _DeviceMenuKind.speaker,
                  onToggle: _session.toggleSpeakerMute,
                  onOpenMenu: () => _toggleDeviceMenu(_DeviceMenuKind.speaker),
                  menuTooltip: 'Switch Speaker',
                )
              else
                _CircularStageControl(
                  key: const ValueKey('call-speaker-control'),
                  icon: _session.isSpeakerMuted
                      ? LucideIcons.volumeX
                      : LucideIcons.volume2,
                  active: !_session.isSpeakerMuted,
                  tooltip: (kIsWeb && caps.canSelectSpeaker)
                      ? 'System default speaker (browser controlled)'
                      : (_session.isSpeakerMuted
                            ? 'Unmute speaker'
                            : 'Mute speaker'),
                  onTap: _session.toggleSpeakerMute,
                ),
              if (caps.canToggleVideo)
                _SplitDeviceControl(
                  key: const ValueKey('call-camera-control'),
                  icon: _session.isCameraEnabled
                      ? LucideIcons.video
                      : LucideIcons.videoOff,
                  label: _session.isCameraEnabled ? 'Camera' : 'Cam Off',
                  active: _session.isCameraEnabled,
                  alertWhenInactive: false,
                  menuOpen: _openMenu == _DeviceMenuKind.camera,
                  onToggle: _session.isConnected ? _session.toggleCamera : null,
                  onOpenMenu: () => _toggleDeviceMenu(_DeviceMenuKind.camera),
                  menuTooltip: 'Switch Camera',
                ),
              if (_session is LiveKitCallController && _session.isConnected)
                Builder(
                  builder: (context) {
                    final lk = _session as LiveKitCallController;
                    final sharing = lk.isScreenSharing;
                    Future<void> pickAndShare() async {
                      if (kIsWeb) {
                        await lk.startScreenShare(captureAudio: true);
                        return;
                      }
                      final sel = await ScreenSharePickerDialog.show(context);
                      if (sel != null) {
                        await lk.startScreenShare(
                          sourceId: sel.sourceId,
                          sourceName: sel.sourceName,
                          captureAudio: sel.captureAudio,
                          mediaMode: sel.mediaMode,
                        );
                      }
                    }

                    return _SplitDeviceControl(
                      key: const ValueKey('call-screen-share-control'),
                      icon: sharing
                          ? LucideIcons.monitorOff
                          : LucideIcons.monitorUp,
                      label: sharing ? 'Stop Share' : 'Share',
                      active: sharing,
                      alertWhenInactive: false,
                      menuOpen: false,
                      menuTooltip: 'Choose screen or window',
                      onToggle: () async {
                        if (sharing) {
                          await lk.stopScreenShare();
                          return;
                        }
                        await pickAndShare();
                      },
                      onOpenMenu: () => unawaited(pickAndShare()),
                    );
                  },
                )
              else if (_session is TalkCallSessionController &&
                  _session.isConnected)
                Builder(
                  builder: (context) {
                    final talk = _session as TalkCallSessionController;
                    final sharing = talk.isScreenSharing;
                    Future<void> pickAndAttach() async {
                      if (kIsWeb) {
                        await talk.toggleScreenShare(sourceName: 'Browser Tab');
                        return;
                      }
                      final sel = await ScreenSharePickerDialog.show(context);
                      if (sel != null) {
                        await talk.toggleScreenShare(
                          sourceName: sel.sourceName,
                        );
                      }
                    }

                    return _SplitDeviceControl(
                      key: const ValueKey('call-screen-share-control'),
                      icon: sharing
                          ? LucideIcons.monitorOff
                          : LucideIcons.monitorUp,
                      label: sharing ? 'Stop Share' : 'Share',
                      active: sharing,
                      alertWhenInactive: false,
                      menuOpen: false,
                      menuTooltip: 'Choose screen or window to share with Ino',
                      onToggle: () async {
                        if (sharing) {
                          await talk.toggleScreenShare();
                          return;
                        }
                        await pickAndAttach();
                      },
                      onOpenMenu: () => unawaited(pickAndAttach()),
                    );
                  },
                ),
              if (showInterruptIno)
                _CircularStageControl(
                  key: const ValueKey('interrupt-ino-button'),
                  icon: LucideIcons.square,
                  tooltip: 'Interrupt Ino',
                  active: true,
                  alertWhenInactive: false,
                  onTap: () => unawaited(_session.sendInterrupt()),
                ),
              if (showAskIno)
                _CircularStageControl(
                  key: const ValueKey('ask-ino-button'),
                  icon: LucideIcons.sparkles,
                  tooltip: _session.pushToAskActive ? 'Asking Ino' : 'Ask Ino',
                  active: _session.pushToAskActive,
                  alertWhenInactive: false,
                  onTap: () => unawaited(
                    _session.sendPushToAsk(active: !_session.pushToAskActive),
                  ),
                ),
              if (showSummonIno)
                _CircularStageControl(
                  key: const ValueKey('invite-ino-button'),
                  icon: LucideIcons.sparkles,
                  tooltip: 'Invite Ino',
                  active: false,
                  alertWhenInactive: false,
                  onTap: () => unawaited(_session.summonIno()),
                ),
              _CircularStageControl(
                key: const ValueKey('call-leave-control'),
                icon: LucideIcons.phoneOff,
                tooltip: 'Leave call',
                active: false,
                danger: true,
                onTap: _endCall,
              ),
            ],
          ),
        ),
      ),
    );
  }
}
