import 'package:flutter/material.dart';

import 'package:intochat_os_flutter_shell/src/chat/patterns/patterns.dart';

import '../../primitives/primitives.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';

class ChatLoadingState extends StatelessWidget {
  const ChatLoadingState({super.key});

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Center(
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          WorkingSpinner(size: 14, color: c.accent),
          const SizedBox(width: 8),
          Text(
            'Loading conversation…',
            style: UiType.textStyle(13.5, color: c.textMuted),
          ),
        ],
      ),
    );
  }
}

class ChatPeerEmptyState extends StatelessWidget {
  const ChatPeerEmptyState({super.key, required this.title, this.avatarUrl});

  final String title;
  final String? avatarUrl;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Column(
      mainAxisSize: MainAxisSize.min,
      children: [
        UiAvatar(name: title, imageUrl: avatarUrl, size: 48),
        const SizedBox(height: 14),
        Text(
          title,
          textAlign: TextAlign.center,
          style: UiType.displayStyle(
            20,
            weight: FontWeight.w700,
            color: c.textStrong,
          ),
        ),
        const SizedBox(height: 6),
        Text(
          'Messages in this conversation are end-to-end encrypted.',
          textAlign: TextAlign.center,
          style: UiType.textStyle(13.5, color: c.textMuted, height: 1.45),
        ),
      ],
    );
  }
}

class ChatInoEmptyHero extends StatelessWidget {
  const ChatInoEmptyHero({
    super.key,
    required this.singleColumn,
    required this.onPickPrompt,
  });

  final bool singleColumn;
  final ValueChanged<String> onPickPrompt;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Column(
      mainAxisSize: MainAxisSize.min,
      children: [
        const UiInoTile(size: 52),
        const SizedBox(height: 16),
        Text(
          'How can I help?',
          textAlign: TextAlign.center,
          style: UiType.displayStyle(
            singleColumn ? 22 : 26,
            weight: FontWeight.w700,
            color: c.textStrong,
          ),
        ),
      ],
    );
  }
}
