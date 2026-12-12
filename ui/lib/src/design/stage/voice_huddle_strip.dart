import 'package:flutter/material.dart';

import '../../theme/colors/ui_colors.dart';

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
    final theme = Theme.of(context);
    final c = UiColors.of(context);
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
          Icon(Icons.graphic_eq, size: 16, color: c.accent),
          const SizedBox(width: 8),
          Text(
            'Huddle',
            style: theme.textTheme.labelMedium?.copyWith(
              color: c.textStrong,
              fontWeight: FontWeight.w600,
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
                        borderRadius: BorderRadius.circular(999),
                        border: Border.all(color: c.borderHairline, width: 1),
                      ),
                      child: Text(
                        p,
                        style: theme.textTheme.labelSmall?.copyWith(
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
            icon: Icon(Icons.auto_awesome, size: 14, color: c.accent),
            label: const Text('Ask Ino'),
          ),
          IconButton(
            key: const ValueKey('huddle-mute'),
            tooltip: isMuted ? 'Unmute' : 'Mute',
            icon: Icon(
              isMuted ? Icons.mic_off_outlined : Icons.mic_none_outlined,
              size: 16,
              color: isMuted ? theme.colorScheme.error : c.textStrong,
            ),
            onPressed: onToggleMute,
          ),
          IconButton(
            key: const ValueKey('huddle-leave'),
            tooltip: 'Leave huddle',
            icon: Icon(
              Icons.call_end_outlined,
              size: 16,
              color: theme.colorScheme.error,
            ),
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
    final theme = Theme.of(context);
    final c = UiColors.of(context);
    return InkWell(
      key: const ValueKey('homescreen-ino-voice-card'),
      onTap: onStartVoice,
      borderRadius: BorderRadius.circular(14),
      child: Container(
        padding: const EdgeInsets.all(16),
        decoration: BoxDecoration(
          color: c.surfaceCard,
          borderRadius: BorderRadius.circular(14),
          border: Border.all(
            color: isListening ? c.accent : c.borderHairline,
            width: 1,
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
                isListening ? Icons.graphic_eq : Icons.mic_none_outlined,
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
                    style: theme.textTheme.titleSmall?.copyWith(
                      color: c.textStrong,
                      fontWeight: FontWeight.w600,
                    ),
                  ),
                  Text(
                    'Press Space or click to speak',
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: theme.textTheme.bodySmall?.copyWith(color: c.muted),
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
