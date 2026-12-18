import 'package:flutter/material.dart';

import '../../primitives/primitives.dart';
import '../../theme/colors/ui_colors.dart';
import '../../theme/mix/ui_theme.dart';
import '../../theme/tokens/ui_shadows.dart';
import '../../theme/tokens/ui_tokens.dart';

class ChatSlashCommandItem {
  const ChatSlashCommandItem({
    required this.command,
    required this.description,
  });

  final String command;
  final String description;
}

List<ChatSlashCommandItem> matchChatSlashCommands({
  required String text,
  required String? dismissedDraft,
  required bool canCall,
}) {
  if (!text.startsWith('/') || text.contains('\n') || text.length > 24) {
    return const [];
  }
  if (dismissedDraft == text) return const [];
  final q = text.substring(1).trim().toLowerCase();
  final all = <ChatSlashCommandItem>[
    const ChatSlashCommandItem(
      command: '/new',
      description: 'Start a fresh Ino chat',
    ),
    const ChatSlashCommandItem(
      command: '/history',
      description: 'Browse archived chats',
    ),
    const ChatSlashCommandItem(
      command: '/friends',
      description: 'Open People & Friends',
    ),
    if (canCall) ...[
      const ChatSlashCommandItem(
        command: '/call',
        description: 'Start a voice call',
      ),
      const ChatSlashCommandItem(
        command: '/video',
        description: 'Start a video call',
      ),
    ],
    const ChatSlashCommandItem(
      command: '/clear',
      description: 'Clear Today sessions',
    ),
  ];
  if (q.isEmpty) return all;
  return [
    for (final item in all)
      if (item.command.toLowerCase().contains(q) ||
          item.description.toLowerCase().contains(q))
        item,
  ];
}

class ChatSlashCommandMenu extends StatelessWidget {
  const ChatSlashCommandMenu({
    super.key,
    required this.items,
    required this.selectedIndex,
    required this.onSelect,
  });

  final List<ChatSlashCommandItem> items;
  final int selectedIndex;
  final ValueChanged<ChatSlashCommandItem> onSelect;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return UiAcrylicSurface(
      key: const ValueKey('chat-slash-menu'),
      radius: UiRadius.button,
      shadows: UiShadows.xl(c),
      padding: const EdgeInsets.symmetric(vertical: 6, horizontal: 6),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          for (var i = 0; i < items.length; i++)
            InkWell(
              key: ValueKey('slash-cmd:${items[i].command}'),
              borderRadius: BorderRadius.circular(UiRadius.xs),
              onTap: () => onSelect(items[i]),
              child: Container(
                height: 32,
                padding: const EdgeInsets.symmetric(horizontal: 10),
                decoration: BoxDecoration(
                  color: i == selectedIndex
                      ? c.accentTint
                      : UiColors.transparent,
                  borderRadius: BorderRadius.circular(UiRadius.xs),
                ),
                child: Row(
                  children: [
                    SizedBox(
                      width: 80,
                      child: Text(
                        items[i].command,
                        style: UiType.textStyle(
                          13,
                          weight: FontWeight.w600,
                          color: i == selectedIndex ? c.accent : c.textStrong,
                        ),
                      ),
                    ),
                    Expanded(
                      child: Text(
                        items[i].description,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: UiType.textStyle(13, color: c.textMuted),
                      ),
                    ),
                  ],
                ),
              ),
            ),
        ],
      ),
    );
  }
}
