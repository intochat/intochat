part of 'chat_sidebar.dart';

extension _ChatSidebarRows on _ChatSidebarState {
  Widget _buildTopRail(BuildContext context, UiColors c) {
    return Padding(
      padding: const EdgeInsets.fromLTRB(8, 8, 8, 6),
      child: Row(
        children: [
          UiMixIconButton(
            key: const ValueKey('sidebar-hide-btn'),
            icon: LucideIcons.panelLeftClose,
            tooltip: 'Hide sidebar',
            size: 28,
            iconSize: 15,
            onPressed: widget.onHideSidebar,
          ),
          const Spacer(),
          UiMixIconButton(
            key: const ValueKey('sidebar-search-toggle'),
            icon: LucideIcons.search,
            tooltip: _searchOpen ? 'Close search' : 'Search chats',
            size: 28,
            iconSize: 15,
            onPressed: _toggleSearch,
          ),
          const SizedBox(width: 4),
          UiPopover(
            key: const ValueKey('sidebar-new-menu'),
            controller: _newMenuCtrl,
            padding: const EdgeInsets.all(6),
            positioning: const OverlayPositionConfig(
              side: OverlaySide.bottom,
              alignment: OverlayAlignment.end,
              sideOffset: 6,
            ),
            trigger: Container(
              height: 28,
              padding: const EdgeInsets.symmetric(horizontal: 8),
              decoration: BoxDecoration(
                color: c.surfaceCard,
                borderRadius: BorderRadius.circular(UiRadius.sm),
                border: Border.all(color: c.borderHairline),
              ),
              child: Row(
                mainAxisSize: MainAxisSize.min,
                children: [
                  Icon(LucideIcons.plus, size: 14, color: c.textStrong),
                  const SizedBox(width: 4),
                  Text(
                    'New',
                    style: UiType.textStyle(
                      12.5,
                      weight: FontWeight.w600,
                      color: c.textStrong,
                    ),
                  ),
                ],
              ),
            ),
            popoverBuilder: (_) => Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                NakedButton(
                  onPressed: () {
                    _newMenuCtrl.close();
                    unawaited(widget.controller.createNewInoChat());
                  },
                  child: const Padding(
                    padding: EdgeInsets.symmetric(horizontal: 10, vertical: 8),
                    child: _MenuRow(
                      icon: LucideIcons.messageSquarePlus,
                      label: 'New Ino chat',
                    ),
                  ),
                ),
                NakedButton(
                  onPressed: () {
                    _newMenuCtrl.close();
                    widget.onCreateRoom();
                  },
                  child: const Padding(
                    padding: EdgeInsets.symmetric(horizontal: 10, vertical: 8),
                    child: _MenuRow(
                      icon: LucideIcons.users,
                      label: 'New encrypted room',
                    ),
                  ),
                ),
              ],
            ),
          ),
        ],
      ),
    );
  }

  Widget _buildFavouritesStrip(
    UiColors c,
    List<ChatShelfThreadDto> favourites,
  ) {
    final visible = favourites.take(4).toList();
    return Padding(
      padding: const EdgeInsets.fromLTRB(4, 4, 4, 6),
      child: Row(
        children: [
          for (var i = 0; i < 4; i++) ...[
            if (i > 0) const SizedBox(width: 6),
            Expanded(
              child: i < visible.length
                  ? _FavouriteTile(
                      thread: visible[i],
                      selected:
                          widget.controller.mode == ChatWorkspaceMode.thread &&
                          widget.controller.activeThreadId ==
                              visible[i].threadId,
                      onTap: () => unawaited(
                        widget.controller.selectThread(visible[i].threadId),
                      ),
                    )
                  : const SizedBox(height: 44),
            ),
          ],
        ],
      ),
    );
  }

  Widget _buildThreadRow(UiColors c, ChatShelfThreadDto thread) {
    if (_renamingThreadId == thread.threadId) {
      return _InlineRenameRow(
        initialTitle: thread.title,
        onCommit: (nextTitle) {
          _setRenamingThreadId(null);
          unawaited(widget.controller.renameThread(thread.threadId, nextTitle));
        },
        onCancel: () => _setRenamingThreadId(null),
      );
    }
    final selected =
        widget.controller.mode == ChatWorkspaceMode.thread &&
        widget.controller.activeThreadId == thread.threadId;
    final isLiveCall =
        thread.inCall || widget.activeCallThreadId == thread.threadId;

    Widget leading;
    if (thread.isMain) {
      leading = const UiInoTile(size: 24);
    } else if (thread.kind == ChatThreadKind.dm ||
        thread.kind == ChatThreadKind.room) {
      leading = UiAvatar(
        name: thread.title,
        imageUrl: thread.avatarUrl,
        size: 24,
        statusIcon: isLiveCall
            ? LucideIcons.radio
            : (thread.online
                  ? LucideIcons.lock
                  : (thread.kind == ChatThreadKind.room
                        ? LucideIcons.users
                        : null)),
        statusColor: isLiveCall
            ? c.done
            : (thread.online ? c.done : c.textMuted),
      );
    } else {
      leading = Icon(
        LucideIcons.messageSquare,
        size: 15,
        color: selected ? c.textStrong : c.textMuted,
      );
    }

    Widget? trailing;
    if (isLiveCall) {
      trailing = Container(
        key: ValueKey('sidebar-live-call:${thread.threadId}'),
        padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 2),
        decoration: BoxDecoration(
          color: c.surfaceInk,
          borderRadius: BorderRadius.circular(UiRadius.pill),
        ),
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            Icon(LucideIcons.radio, size: 11, color: c.done),
            const SizedBox(width: 3),
            Text(
              'Live',
              style: UiType.textStyle(
                11.5,
                weight: FontWeight.w600,
                color: c.onInk,
              ),
            ),
          ],
        ),
      );
    } else if (thread.unreadCount > 0 && !thread.working) {
      trailing = Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          Icon(LucideIcons.hand, size: 13, color: c.accent),
          const SizedBox(width: 4),
          Text(
            '${thread.unreadCount}',
            style: UiType.tabularStyle(
              12,
              weight: FontWeight.w600,
              color: c.accent,
            ),
          ),
        ],
      );
    } else if (thread.pinned) {
      trailing = UiMixIconButton(
        key: ValueKey('sidebar-unpin:${thread.threadId}'),
        icon: LucideIcons.pinOff,
        tooltip: 'Unpin',
        size: 22,
        iconSize: 12,
        onPressed: () => unawaited(widget.controller.togglePin(thread)),
      );
    }

    final canInlineRename =
        !thread.isMain &&
        (thread.kind == ChatThreadKind.ino ||
            thread.kind == ChatThreadKind.room);
    final canMoveToHistory =
        !thread.pinned && !thread.isMain && thread.kind == ChatThreadKind.ino;

    return _HoverSessionRow(
      onDoubleTap: canInlineRename
          ? () => _setRenamingThreadId(thread.threadId)
          : null,
      hoverTrailing: canMoveToHistory
          ? UiMixIconButton(
              key: ValueKey('sidebar-archive:${thread.threadId}'),
              icon: LucideIcons.x,
              tooltip: 'Move to History',
              size: 22,
              iconSize: 12,
              onPressed: () =>
                  unawaited(widget.controller.archiveThread(thread.threadId)),
            )
          : null,
      child: UiSessionRow(
        key: ValueKey('sidebar-thread:${thread.threadId}'),
        title: thread.title,
        preview: thread.preview,
        leading: leading,
        active: selected,
        unread: 0,
        working: thread.working,
        trailing: trailing,
        onTap: () => unawaited(widget.controller.selectThread(thread.threadId)),
      ),
    );
  }

  Widget _buildFriendContactRow(UiColors c, FriendEntryDto friend) {
    return UiSessionRow(
      key: ValueKey('sidebar-contact:${friend.account}'),
      title: friend.displayName,
      preview: friend.handle.isNotEmpty
          ? '@${friend.handle.replaceFirst(RegExp(r'^@+'), '')}'
          : null,
      leading: UiAvatar(
        name: friend.displayName,
        imageUrl: friend.avatarUrl,
        size: 24,
        statusIcon: friend.online ? LucideIcons.lock : null,
        statusColor: friend.online ? c.done : c.textMuted,
      ),
      active: false,
      onTap: () => unawaited(widget.controller.openOrCreateDm(friend)),
    );
  }

  Widget? _buildFooterTrailing(
    UiColors c, {
    required int count,
    int highlightCount = 0,
  }) {
    if (highlightCount > 0) {
      return Container(
        padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 1),
        decoration: BoxDecoration(
          color: c.accentTint,
          borderRadius: BorderRadius.circular(UiRadius.pill),
        ),
        child: Text(
          '$highlightCount',
          style: UiType.tabularStyle(
            11.5,
            weight: FontWeight.w700,
            color: c.accent,
          ),
        ),
      );
    }
    if (count > 0) {
      return Text('$count', style: UiType.tabularStyle(12, color: c.textMuted));
    }
    return null;
  }
}
