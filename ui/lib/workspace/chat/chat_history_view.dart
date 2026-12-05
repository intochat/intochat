import 'dart:async';

import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../src/primitives/button.dart';
import '../../src/primitives/field.dart';
import '../../src/theme/ui_colors.dart';
import '../../src/theme/ui_theme.dart';
import '../../src/theme/ui_tokens.dart';
import 'chat_workspace_client.dart';
import 'chat_workspace_controller.dart';

/// Searchable archived sessions view (`DESIGN.md §13.1`) with 1-click Restore.
class ChatHistoryView extends StatefulWidget {
  const ChatHistoryView({super.key, required this.controller});

  final ChatWorkspaceController controller;

  @override
  State<ChatHistoryView> createState() => _ChatHistoryViewState();
}

class _ChatHistoryViewState extends State<ChatHistoryView> {
  final _searchCtrl = TextEditingController();
  String _query = '';

  @override
  void dispose() {
    _searchCtrl.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final archived = widget.controller.shelf.archivedThreads;
    final needle = _query.trim().toLowerCase();
    final filtered = needle.isEmpty
        ? archived
        : [
            for (final t in archived)
              if (t.title.toLowerCase().contains(needle) ||
                  (t.preview?.toLowerCase().contains(needle) ?? false))
                t,
          ];

    return ColoredBox(
      key: const ValueKey('chat-history-view'),
      color: c.surfacePage,
      child: Center(
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 760),
          child: ListView(
            padding: const EdgeInsets.symmetric(horizontal: 24, vertical: 24),
            children: [
              Text(
                'History',
                style: UiType.displayStyle(
                  28,
                  weight: FontWeight.w800,
                  color: c.textStrong,
                ),
              ),
              const SizedBox(height: 4),
              Text(
                'Archived chats stay searchable and can be restored to your sidebar any time.',
                style: UiType.textStyle(14, color: c.textMuted, height: 1.4),
              ),
              const SizedBox(height: 16),
              UiMixField(
                key: const ValueKey('chat-history-search'),
                label: '',
                controller: _searchCtrl,
                leadingIcon: 'search',
                placeholder: 'Search archived chats',
                clearable: true,
                onChanged: (value) => setState(() => _query = value),
              ),
              const SizedBox(height: 16),
              if (filtered.isEmpty)
                Container(
                  padding: const EdgeInsets.symmetric(
                    horizontal: 24,
                    vertical: 32,
                  ),
                  decoration: BoxDecoration(
                    color: c.surfaceCard,
                    borderRadius: BorderRadius.circular(tokens.card),
                    border: Border.all(color: c.borderHairline),
                  ),
                  child: Column(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      Icon(LucideIcons.archive, size: 24, color: c.textMuted),
                      const SizedBox(height: 10),
                      Text(
                        archived.isEmpty
                            ? 'No archived chats yet'
                            : 'No archived chats match "$_query"',
                        style: UiType.textStyle(
                          15,
                          weight: FontWeight.w600,
                          color: c.textStrong,
                        ),
                      ),
                    ],
                  ),
                )
              else
                Container(
                  decoration: BoxDecoration(
                    color: c.surfaceCard,
                    borderRadius: BorderRadius.circular(tokens.card),
                    border: Border.all(color: c.borderHairline),
                  ),
                  child: Column(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      for (var i = 0; i < filtered.length; i++) ...[
                        if (i > 0)
                          Container(height: 1, color: c.borderHairline),
                        _ArchivedRow(
                          thread: filtered[i],
                          onRestore: () => unawaited(
                            widget.controller.restoreThread(
                              filtered[i].threadId,
                            ),
                          ),
                        ),
                      ],
                    ],
                  ),
                ),
            ],
          ),
        ),
      ),
    );
  }
}

class _ArchivedRow extends StatelessWidget {
  const _ArchivedRow({required this.thread, required this.onRestore});

  final ChatShelfThreadDto thread;
  final VoidCallback onRestore;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Padding(
      key: ValueKey('archived-thread:${thread.threadId}'),
      padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 12),
      child: Row(
        children: [
          Icon(
            thread.kind == ChatThreadKind.room
                ? LucideIcons.users
                : LucideIcons.messageSquare,
            size: 16,
            color: c.textMuted,
          ),
          const SizedBox(width: 12),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              mainAxisSize: MainAxisSize.min,
              children: [
                Text(
                  thread.title,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(
                    14,
                    weight: FontWeight.w600,
                    color: c.textStrong,
                  ),
                ),
                if (thread.preview != null && thread.preview!.isNotEmpty) ...[
                  const SizedBox(height: 2),
                  Text(
                    thread.preview!,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: UiType.textStyle(12.5, color: c.textMuted),
                  ),
                ],
              ],
            ),
          ),
          const SizedBox(width: 12),
          UiMixButton.preset(
            key: ValueKey('restore-thread:${thread.threadId}'),
            label: 'Restore',
            iconData: LucideIcons.rotateCcw,
            style: UiMixButtonStyle.secondary,
            compact: true,
            onPressed: onRestore,
          ),
        ],
      ),
    );
  }
}
