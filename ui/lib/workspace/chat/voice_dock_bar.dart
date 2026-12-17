import 'dart:async';

import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../src/calls/livekit_call_controller.dart';
import '../../src/primitives/primitives.dart';
import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/mix/ui_theme.dart';
import '../../src/theme/tokens/ui_tokens.dart';
import 'spaces_controller.dart';

/// Discord-style persistent bottom voice status bar when connected to a Space
/// `voice-stage` lounge (with optional [LiveKitCallController] binding),
/// featuring mute, deafen, 60fps screen-share toggle, and disconnect while
/// browsing any `#text` or `feed` channel.
class VoiceDockBar extends StatelessWidget {
  const VoiceDockBar({
    super.key,
    required this.controller,
    this.liveKitController,
  });

  final SpacesController controller;
  final LiveKitCallController? liveKitController;

  @override
  Widget build(BuildContext context) {
    final lounge = controller.voiceLounge;
    if (lounge == null) return const SizedBox.shrink();

    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final lk = liveKitController;

    final muted = lk != null ? !lk.isMicEnabled : lounge.muted;
    final deafened = lk != null ? lk.isSpeakerMuted : lounge.deafened;
    final sharing = lk != null ? lk.isScreenSharing : lounge.screenSharing60Fps;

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
                  if (lk != null) {
                    unawaited(lk.disconnect());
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
                    if (lk != null) {
                      unawaited(lk.toggleMic());
                    }
                    controller.toggleVoiceMute();
                  },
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
                    if (lk != null) {
                      unawaited(lk.toggleSpeakerMute());
                    }
                    controller.toggleVoiceDeafen();
                  },
                ),
              ),
              SizedBox(width: tokens.p6),
              Expanded(
                child: _DockToggleButton(
                  key: const ValueKey('voice-dock-screen-btn'),
                  icon: LucideIcons.monitorUp,
                  label: '60fps',
                  active: sharing,
                  highlight: sharing,
                  onTap: () {
                    if (lk != null) {
                      if (lk.isScreenSharing) {
                        unawaited(lk.stopScreenShare());
                      } else {
                        unawaited(lk.startScreenShare(mediaMode: true));
                      }
                    }
                    controller.toggleVoiceScreenShare60Fps();
                  },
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
    this.danger = false,
    this.highlight = false,
  });

  final IconData icon;
  final String label;
  final bool active;
  final bool danger;
  final bool highlight;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final bg = danger ? c.errorBg : (highlight ? c.accentTint : c.surfaceSunk);
    final fg = danger
        ? c.error
        : (highlight ? c.accent : (active ? c.textStrong : c.textMuted));

    return InkWell(
      onTap: onTap,
      borderRadius: BorderRadius.circular(tokens.sm),
      child: Container(
        height: 28,
        padding: EdgeInsets.symmetric(horizontal: tokens.p6),
        decoration: BoxDecoration(
          color: bg,
          borderRadius: BorderRadius.circular(tokens.sm),
          border: Border.all(
            color: danger ? c.error : (highlight ? c.accent : c.borderHairline),
          ),
        ),
        child: Row(
          mainAxisAlignment: MainAxisAlignment.center,
          children: [
            Icon(icon, size: 13, color: fg),
            SizedBox(width: tokens.p4),
            Flexible(
              child: Text(
                label,
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
                style: UiType.textStyle(
                  11.5,
                  weight: FontWeight.w600,
                  color: fg,
                ),
              ),
            ),
          ],
        ),
      ),
    );
  }
}
