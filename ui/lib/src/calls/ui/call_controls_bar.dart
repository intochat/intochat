import 'dart:async';

import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../theme/colors/ui_colors.dart';
import '../domain/call_session.dart';
import '../domain/call_state.dart';
import 'screen_share_picker.dart';

class CallControlsBar extends StatelessWidget {
  const CallControlsBar({
    super.key,
    required this.session,
    required this.state,
    this.onHangUp,
    this.onMinimize,
  });

  final CallSession session;
  final CallState state;
  final VoidCallback? onHangUp;
  final VoidCallback? onMinimize;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 10),
      decoration: BoxDecoration(
        color: c.elevated,
        borderRadius: BorderRadius.circular(999),
        border: Border.all(color: c.borderHairline),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          _ControlButton(
            icon: state.micEnabled ? LucideIcons.mic : LucideIcons.micOff,
            tooltip: state.micEnabled ? 'Mute microphone' : 'Unmute microphone',
            danger: !state.micEnabled,
            onPressed: () => unawaited(session.toggleMic()),
          ),
          const SizedBox(width: 8),
          _ControlButton(
            icon: state.speakerMuted
                ? LucideIcons.volumeX
                : LucideIcons.volume2,
            tooltip: state.speakerMuted ? 'Unmute speaker' : 'Mute speaker',
            danger: state.speakerMuted,
            onPressed: () => unawaited(session.toggleSpeakerMute()),
          ),
          if (state.canToggleVideo) ...[
            const SizedBox(width: 8),
            _ControlButton(
              icon: state.cameraEnabled
                  ? LucideIcons.video
                  : LucideIcons.videoOff,
              tooltip: state.cameraEnabled
                  ? 'Turn camera off'
                  : 'Turn camera on',
              active: state.cameraEnabled,
              onPressed: () => unawaited(session.toggleCamera()),
            ),
          ],
          if (state.canScreenShare) ...[
            const SizedBox(width: 8),
            _ControlButton(
              icon: LucideIcons.monitorUp,
              tooltip: state.screenSharing ? 'Stop sharing' : 'Share screen',
              active: state.screenSharing,
              onPressed: () async {
                if (state.screenSharing) {
                  await session.toggleScreenShare();
                  return;
                }
                final picked = await ScreenSharePickerDialog.show(context);
                if (picked != null) {
                  await session.toggleScreenShare(
                    sourceId: picked.sourceId,
                    captureAudio: picked.captureAudio,
                  );
                }
              },
            ),
          ],
          if (state.agentPhase == CallAgentPhase.speaking &&
              state.canInterrupt) ...[
            const SizedBox(width: 8),
            _ControlButton(
              icon: LucideIcons.hand,
              tooltip: 'Interrupt Ino',
              active: true,
              onPressed: () => unawaited(session.interruptAssistant()),
            ),
          ],
          if (state.canSummonIno && !state.includeIno) ...[
            const SizedBox(width: 8),
            _ControlButton(
              icon: LucideIcons.sparkles,
              tooltip: 'Summon Ino',
              onPressed: () => unawaited(session.summonIno()),
            ),
          ],
          if (onMinimize != null) ...[
            const SizedBox(width: 8),
            _ControlButton(
              icon: LucideIcons.minimize2,
              tooltip: 'Minimize call',
              onPressed: onMinimize!,
            ),
          ],
          const SizedBox(width: 12),
          _ControlButton(
            icon: LucideIcons.phoneOff,
            tooltip: 'End call',
            danger: true,
            solidDanger: true,
            onPressed: () {
              if (onHangUp != null) {
                onHangUp!();
              } else {
                unawaited(session.disconnect());
              }
            },
          ),
        ],
      ),
    );
  }
}

class _ControlButton extends StatelessWidget {
  const _ControlButton({
    required this.icon,
    required this.tooltip,
    required this.onPressed,
    this.active = false,
    this.danger = false,
    this.solidDanger = false,
  });

  final IconData icon;
  final String tooltip;
  final VoidCallback onPressed;
  final bool active;
  final bool danger;
  final bool solidDanger;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final bg = solidDanger
        ? c.error
        : active
        ? c.accent.withValues(alpha: 0.2)
        : c.surface;
    final fg = solidDanger
        ? Colors.white
        : danger
        ? c.error
        : active
        ? c.accent
        : c.strong;
    return Tooltip(
      message: tooltip,
      child: InkWell(
        onTap: onPressed,
        borderRadius: BorderRadius.circular(999),
        child: Container(
          width: 40,
          height: 40,
          decoration: BoxDecoration(color: bg, shape: BoxShape.circle),
          child: Icon(icon, size: 18, color: fg),
        ),
      ),
    );
  }
}
