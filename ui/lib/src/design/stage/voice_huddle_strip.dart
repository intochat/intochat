import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../theme/colors/ui_colors.dart';
import '../../theme/tokens/ui_tokens.dart';
import '../../theme/tokens/ui_type.dart';

/// Compact Voice Huddle Strip (`DESIGN.md` flat materiality) shown at the top of
/// `ConversationView` during a multi-party You + Friends + Ino huddle.
class VoiceHuddleStrip extends StatelessWidget {
  const VoiceHuddleStrip({
    super.key,
    required this.participants,
    required this.isMuted,
    required this.onToggleMute,
    required this.onPushToAskIno,
    required this.onLeave,
    this.onShareScreen,
    this.activeVisionWindow,
  });

  final List<String> participants;
  final bool isMuted;
  final VoidCallback onToggleMute;
  final VoidCallback onPushToAskIno;
  final VoidCallback onLeave;
  final VoidCallback? onShareScreen;
  final String? activeVisionWindow;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Container(
      key: const ValueKey('voice-huddle-strip'),
      height: 44,
      padding: const EdgeInsets.symmetric(horizontal: 12),
      decoration: BoxDecoration(
        color: c.surfaceSunk,
        border: Border(bottom: BorderSide(color: c.borderHairline, width: 1)),
      ),
      child: Row(
        children: [
          Icon(LucideIcons.audioLines, size: 16, color: c.accent),
          const SizedBox(width: 8),
          Text(
            'Huddle',
            style: UiType.textStyle(
              13,
              weight: FontWeight.w600,
              color: c.textStrong,
            ),
          ),
          const SizedBox(width: 10),
          Expanded(
            child: SingleChildScrollView(
              scrollDirection: Axis.horizontal,
              child: Row(
                children: [
                  for (final p in participants) ...[
                    Container(
                      margin: const EdgeInsets.only(right: 6),
                      padding: const EdgeInsets.symmetric(
                        horizontal: 8,
                        vertical: 3,
                      ),
                      decoration: BoxDecoration(
                        color: c.surfaceCard,
                        borderRadius: BorderRadius.circular(tokens.pill),
                        border: Border.all(color: c.borderHairline, width: 1),
                      ),
                      child: Text(
                        p,
                        style: UiType.textStyle(
                          12,
                          weight: FontWeight.w500,
                          color: c.textStrong,
                        ),
                      ),
                    ),
                  ],
                ],
              ),
            ),
          ),
          TextButton.icon(
            key: const ValueKey('huddle-ask-ino'),
            onPressed: onPushToAskIno,
            icon: Icon(LucideIcons.sparkles, size: 14, color: c.accent),
            label: Text(
              'Ask Ino',
              style: UiType.textStyle(
                12.5,
                weight: FontWeight.w600,
                color: c.accent,
              ),
            ),
          ),
          IconButton(
            key: const ValueKey('huddle-mute'),
            tooltip: isMuted ? 'Unmute' : 'Mute',
            icon: Icon(
              isMuted ? LucideIcons.micOff : LucideIcons.mic,
              size: 16,
              color: isMuted ? c.error : c.textStrong,
            ),
            onPressed: onToggleMute,
          ),
          IconButton(
            key: const ValueKey('huddle-leave'),
            tooltip: 'Leave huddle',
            icon: Icon(LucideIcons.phoneOff, size: 16, color: c.error),
            onPressed: onLeave,
          ),
        ],
      ),
    );
  }
}

/// Calm Homescreen Ino Voice Persona Orb widget (`DESIGN.md` §10.1):
/// 1-click or `Space` to start/resume live voice-to-voice conversation with Ino.
class InoVoicePersonaCard extends StatelessWidget {
  const InoVoicePersonaCard({
    super.key,
    required this.onStartVoice,
    this.isListening = false,
  });

  final VoidCallback onStartVoice;
  final bool isListening;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return InkWell(
      key: const ValueKey('homescreen-ino-voice-card'),
      onTap: onStartVoice,
      borderRadius: BorderRadius.circular(tokens.card),
      child: Container(
        padding: const EdgeInsets.all(16),
        decoration: BoxDecoration(
          color: c.surfaceCard,
          borderRadius: BorderRadius.circular(tokens.card),
          border: Border.all(
            color: isListening ? c.accent : c.borderHairline,
            width: isListening ? 1.5 : 1,
          ),
        ),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            Container(
              width: 40,
              height: 40,
              decoration: BoxDecoration(
                color: c.surfaceSunk,
                shape: BoxShape.circle,
                border: Border.all(color: c.borderHairline, width: 1),
              ),
              child: Icon(
                isListening ? LucideIcons.audioLines : LucideIcons.mic,
                size: 20,
                color: c.accent,
              ),
            ),
            const SizedBox(width: 12),
            Flexible(
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(
                    isListening ? 'Listening to you…' : 'Talk to Ino',
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: UiType.textStyle(
                      14,
                      weight: FontWeight.w600,
                      color: c.textStrong,
                    ),
                  ),
                  Text(
                    'Press Space or click to speak',
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: UiType.textStyle(12.5, color: c.muted),
                  ),
                ],
              ),
            ),
          ],
        ),
      ),
    );
  }
}
