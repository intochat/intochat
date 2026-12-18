import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../primitives/primitives.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_tokens.dart';

class ChatIncomingCallBanner extends StatelessWidget {
  const ChatIncomingCallBanner({
    super.key,
    required this.title,
    required this.starting,
    required this.onJoinVoice,
    required this.onJoinVideo,
  });

  final String title;
  final bool starting;
  final VoidCallback onJoinVoice;
  final VoidCallback onJoinVideo;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Container(
      key: const ValueKey('chat-thread-active-call-banner'),
      margin: const EdgeInsets.fromLTRB(16, 10, 16, 0),
      padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
      decoration: BoxDecoration(
        color: c.surfaceCard,
        borderRadius: BorderRadius.circular(UiRadius.card),
        border: Border.all(color: c.done.withValues(alpha: 0.45)),
      ),
      child: Row(
        children: [
          Icon(LucideIcons.phoneCall, size: 16, color: c.done),
          const SizedBox(width: 10),
          Expanded(
            child: Text(
              '$title is in a live call — join now',
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              style: UiType.textStyle(
                13,
                weight: FontWeight.w600,
                color: c.textStrong,
              ),
            ),
          ),
          const SizedBox(width: 8),
          UiMixButton.preset(
            key: const ValueKey('chat-thread-join-voice-btn'),
            label: 'Join Voice',
            iconData: LucideIcons.phone,
            style: UiMixButtonStyle.primary,
            compact: true,
            onPressed: starting ? null : onJoinVoice,
          ),
          const SizedBox(width: 6),
          UiMixButton.preset(
            key: const ValueKey('chat-thread-join-video-btn'),
            label: 'Video',
            iconData: LucideIcons.video,
            style: UiMixButtonStyle.secondary,
            compact: true,
            onPressed: starting ? null : onJoinVideo,
          ),
        ],
      ),
    );
  }
}
