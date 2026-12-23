import 'dart:async';

import 'package:flutter/widgets.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../src/calls/calls.dart';
import '../../src/primitives/primitives.dart';
import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/mix/ui_theme.dart';
import '../../src/theme/tokens/ui_tokens.dart';
import 'spaces_controller.dart';

class VoiceDockBar extends StatelessWidget {
  const VoiceDockBar({
    super.key,
    required this.controller,
    this.callSession,
    this.onSelectMic,
    this.onSelectSpeaker,
    this.onSelectCamera,
    this.onSelectScreenSource,
  });

  final SpacesController controller;
  final CallSession? callSession;
  final VoidCallback? onSelectMic;
  final VoidCallback? onSelectSpeaker;
  final VoidCallback? onSelectCamera;
  final VoidCallback? onSelectScreenSource;

  @override
  Widget build(BuildContext context) {
    final lounge = controller.voiceLounge;
    if (lounge == null) return const SizedBox.shrink();

    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final session = callSession;
    final st = session?.state.value;

    final muted = st != null ? !st.micEnabled : lounge.muted;
    final deafened = st != null ? st.speakerMuted : lounge.deafened;
    final sharing = st != null ? st.screenSharing : lounge.screenSharing60Fps;

    return Container(
      key: const ValueKey('space-voice-dock-bar'),
      padding: EdgeInsets.fromLTRB(
        tokens.p10,
        tokens.p8,
        tokens.p10,
        tokens.p10,
      ),
      decoration: BoxDecoration(
        color: c.surfaceCard,
        border: Border(top: BorderSide(color: c.borderHairline)),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            children: [
              Container(
                width: 24,
                height: 24,
                decoration: BoxDecoration(
                  color: c.doneBg,
                  borderRadius: BorderRadius.circular(tokens.xs),
                ),
                child: Icon(LucideIcons.radio, size: 13, color: c.done),
              ),
              SizedBox(width: tokens.p8),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      'Voice Connected',
                      style: UiType.textStyle(
                        11.5,
                        weight: FontWeight.w700,
                        color: c.done,
                      ),
                    ),
                    Text(
                      sharing
                          ? '${lounge.channelName} · 60fps Share'
                          : lounge.channelName,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: UiType.textStyle(12, color: c.textBody),
                    ),
                  ],
                ),
              ),
              UiMixIconButton(
                key: const ValueKey('voice-dock-disconnect-btn'),
                icon: LucideIcons.phoneOff,
                tooltip: 'Disconnect voice lounge',
                size: 28,
                iconSize: 14,
                onPressed: () {
                  if (session != null) {
                    unawaited(session.disconnect());
                  }
                  controller.disconnectVoiceLounge();
                },
              ),
            ],
          ),
          SizedBox(height: tokens.p8),
          Row(
            children: [
              Expanded(
                child: _DockToggleButton(
                  key: const ValueKey('voice-dock-mute-btn'),
                  icon: muted ? LucideIcons.micOff : LucideIcons.mic,
                  label: muted ? 'Muted' : 'Mic',
                  active: !muted,
                  danger: muted,
                  onTap: () {
                    if (session != null) {
                      unawaited(session.toggleMic());
                    }
                    controller.toggleVoiceMute();
                  },
                  onChevronTap: onSelectMic,
                  chevronTooltip: 'Switch microphone',
                ),
              ),
              SizedBox(width: tokens.p6),
              Expanded(
                child: _DockToggleButton(
                  key: const ValueKey('voice-dock-deafen-btn'),
                  icon: deafened ? LucideIcons.volumeX : LucideIcons.headphones,
                  label: deafened ? 'Deaf' : 'Audio',
                  active: !deafened,
                  danger: deafened,
                  onTap: () {
                    if (session != null) {
                      unawaited(session.toggleSpeakerMute());
                    }
                    controller.toggleVoiceDeafen();
                  },
                  onChevronTap: onSelectSpeaker,
                  chevronTooltip: 'Switch speaker',
                ),
              ),
              SizedBox(width: tokens.p6),
              Expanded(
                child: _DockToggleButton(
                  key: const ValueKey('voice-dock-camera-btn'),
                  icon: (st?.cameraEnabled ?? false)
                      ? LucideIcons.video
                      : LucideIcons.videoOff,
                  label: 'Cam',
                  active: st?.cameraEnabled ?? false,
                  highlight: st?.cameraEnabled ?? false,
                  onTap: () {
                    if (session != null) {
                      unawaited(session.toggleCamera());
                    }
                  },
                  onChevronTap: onSelectCamera,
                  chevronTooltip: 'Switch camera',
                ),
              ),
              SizedBox(width: tokens.p6),
              Expanded(
                child: _DockToggleButton(
                  key: const ValueKey('voice-dock-screen-btn'),
                  icon: LucideIcons.monitorUp,
                  label: 'Share',
                  active: sharing,
                  highlight: sharing,
                  onTap: () {
                    if (session != null) {
                      unawaited(session.toggleScreenShare());
                    }
                    controller.toggleVoiceScreenShare60Fps();
                  },
                  onChevronTap: onSelectScreenSource,
                  chevronTooltip: 'Choose screen or window',
                ),
              ),
            ],
          ),
        ],
      ),
    );
  }
}

class _DockToggleButton extends StatelessWidget {
  const _DockToggleButton({
    super.key,
    required this.icon,
    required this.label,
    required this.active,
    required this.onTap,
    this.onChevronTap,
    this.chevronTooltip,
    this.danger = false,
    this.highlight = false,
  });

  final IconData icon;
  final String label;
  final bool active;
  final bool danger;
  final bool highlight;
  final VoidCallback onTap;
  final VoidCallback? onChevronTap;
  final String? chevronTooltip;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final bg = danger ? c.errorBg : (highlight ? c.accentTint : c.surfaceSunk);
    final fg = danger
        ? c.error
        : (highlight ? c.accent : (active ? c.textStrong : c.textMuted));
    final borderColor = danger
        ? c.error
        : (highlight ? c.accent : c.borderHairline);

    return Container(
      height: 28,
      decoration: BoxDecoration(
        color: bg,
        borderRadius: BorderRadius.circular(tokens.sm),
        border: Border.all(color: borderColor),
      ),
      child: Row(
        children: [
          Expanded(
            child: MouseRegion(
              cursor: SystemMouseCursors.click,
              child: GestureDetector(
                onTap: onTap,
                child: Padding(
                  padding: EdgeInsets.symmetric(horizontal: tokens.p4),
                  child: Row(
                    mainAxisAlignment: MainAxisAlignment.center,
                    children: [
                      Icon(icon, size: 12.5, color: fg),
                      SizedBox(width: tokens.p4),
                      Flexible(
                        child: Text(
                          label,
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: UiType.textStyle(
                            11,
                            weight: FontWeight.w600,
                            color: fg,
                          ),
                        ),
                      ),
                    ],
                  ),
                ),
              ),
            ),
          ),
          if (onChevronTap != null) ...[
            Container(width: 1, height: 16, color: borderColor),
            Semantics(
              tooltip: chevronTooltip ?? 'Select device',
              button: true,
              child: MouseRegion(
                cursor: SystemMouseCursors.click,
                child: GestureDetector(
                  onTap: onChevronTap,
                  child: Padding(
                    padding: const EdgeInsets.symmetric(horizontal: 4),
                    child: Icon(LucideIcons.chevronUp, size: 11, color: fg),
                  ),
                ),
              ),
            ),
          ],
        ],
      ),
    );
  }
}
