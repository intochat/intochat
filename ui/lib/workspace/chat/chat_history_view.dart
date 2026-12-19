import 'dart:async';

import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../src/primitives/primitives.dart';
import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/mix/ui_theme.dart';
import '../../src/theme/tokens/ui_shadows.dart';
import '../../src/theme/tokens/ui_tokens.dart';
import 'chat_workspace_client.dart';
import 'chat_workspace_controller.dart';

/// Searchable archived sessions view (`DESIGN.md §13.3`) with hover lift and
/// 1-click Restore.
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
      child: LayoutBuilder(
        builder: (context, constraints) {
          final horizontalPad = constraints.maxWidth < 520 ? 20.0 : 32.0;
          return Center(
            child: ConstrainedBox(
              constraints: const BoxConstraints(maxWidth: 760),
              child: ListView(
                padding: EdgeInsets.symmetric(
                  horizontal: horizontalPad,
                  vertical: 32,
                ),
                children: [
                  Text(
                    'History',
                    style: UiType.displayStyle(
                      28,
                      weight: FontWeight.w800,
                      color: c.textStrong,
                    ),
                  ),
                  const SizedBox(height: 6),
                  Text(
                    'Archived chats stay searchable and can be restored to your sidebar any time.',
                    style: UiType.textStyle(
                      14,
                      color: c.textMuted,
                      height: 1.5,
                    ),
                  ),
                  const SizedBox(height: 18),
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
                        vertical: 36,
                      ),
                      decoration: BoxDecoration(
                        color: c.surfaceCard,
                        borderRadius: BorderRadius.circular(tokens.card),
                        border: Border.all(color: c.borderHairline),
                      ),
                      child: Column(
                        mainAxisSize: MainAxisSize.min,
                        children: [
                          Icon(
                            archived.isEmpty
                                ? LucideIcons.archive
                                : LucideIcons.searchX,
                            size: 26,
                            color: c.textMuted,
                          ),
                          const SizedBox(height: 10),
                          Text(
                            archived.isEmpty
                                ? 'No archived chats yet'
                                : 'No archived chats match "$_query"',
                            textAlign: TextAlign.center,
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
                    Column(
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
                ],
              ),
            ),
          );
        },
      ),
    );
  }
}

class _ArchivedRow extends StatefulWidget {
  const _ArchivedRow({required this.thread, required this.onRestore});

  final ChatShelfThreadDto thread;
  final VoidCallback onRestore;

  @override
  State<_ArchivedRow> createState() => _ArchivedRowState();
}

class _ArchivedRowState extends State<_ArchivedRow> {
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final thread = widget.thread;

    return MouseRegion(
      onEnter: (_) => setState(() => _hover = true),
      onExit: (_) => setState(() => _hover = false),
      child: AnimatedContainer(
        key: ValueKey('archived-thread:${thread.threadId}'),
        duration: UiMotion.effectiveDuration(context, tokens.fast),
        constraints: const BoxConstraints(minHeight: 52),
        padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
        decoration: BoxDecoration(
          color: _hover ? c.surfaceCard : UiColors.transparent,
          borderRadius: BorderRadius.circular(UiRadius.button),
          border: Border.all(
            color: _hover ? c.borderHairline : UiColors.transparent,
          ),
          boxShadow: _hover ? UiShadows.sm(c) : null,
        ),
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
                      weight: FontWeight.w500,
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
              onPressed: widget.onRestore,
            ),
          ],
        ),
      ),
    );
  }
}
