import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../src/design/patterns/session_patterns.dart';
import '../../src/design/patterns/ui_avatar.dart';
import '../../src/primitives/primitives.dart';
import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/mix/ui_theme.dart';
import '../../src/theme/tokens/ui_shadows.dart';
import '../../src/theme/tokens/ui_tokens.dart';
import '../friends/friends_client.dart';
import 'chat_workspace_client.dart';
import 'chat_workspace_controller.dart';

part 'chat_sidebar_items.dart';

/// Unified 264px Warm Ink & Paper Chat & Friends sidebar (`DESIGN.md §13.1–13.2`).
///
/// Sections:
/// - Top rail: single Hide sidebar button on left; Search + `+ New` menu on right.
/// - Favourites 4-col compact tile strip (when populated).
/// - Pinned: Ino (`main`) appears ONCE with [UiInoTile], plus pinned Ino chats.
/// - `FRIENDS & ROOMS`: `+` opens Add Friend sheet directly, pending-request badge
///   opens `People & Friends` in-place, rows render [UiAvatar] + Lucide presence
///   icon (never colour dots) + active call badge when live.
/// - `TODAY`: unpinned Ino sessions + `Clear` button (strictly excluding `main`
///   and pinned threads).
/// - Pinned footer above 1px `borderHairline`: `People & Friends` and `History`.
class ChatSidebar extends StatefulWidget {
  const ChatSidebar({
    super.key,
    required this.controller,
    required this.onHideSidebar,
    required this.onAddFriend,
    required this.onCreateRoom,
    this.activeCallThreadId,
  });

  final ChatWorkspaceController controller;
  final VoidCallback onHideSidebar;
  final VoidCallback onAddFriend;
  final VoidCallback onCreateRoom;
  final String? activeCallThreadId;

  @override
  State<ChatSidebar> createState() => _ChatSidebarState();
}

class _ChatSidebarState extends State<ChatSidebar> {
  bool _searchOpen = false;
  final _searchCtrl = TextEditingController();
  String? _renamingThreadId;

  @override
  void dispose() {
    _searchCtrl.dispose();
    super.dispose();
  }

  List<ChatShelfThreadDto> _filter(List<ChatShelfThreadDto> items) {
    final q = widget.controller.searchQuery.trim().toLowerCase();
    if (q.isEmpty) return items;
    return [
      for (final item in items)
        if (item.title.toLowerCase().contains(q) ||
            (item.preview?.toLowerCase().contains(q) ?? false) ||
            (item.peerHandle?.toLowerCase().contains(q) ?? false))
          item,
    ];
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final ctrl = widget.controller;
    final shelf = ctrl.shelf;

    final favourites = _filter(shelf.favourites);
    final pinned = _filter(shelf.pinnedInoThreads);
    final friendsAndRooms = _filter(shelf.friendsAndRooms);
    final today = List<ChatShelfThreadDto>.of(_filter(shelf.todayInoSessions))
      ..sort((a, b) {
        final aTime = a.updatedAt;
        final bTime = b.updatedAt;
        if (aTime == null && bTime == null) return 0;
        if (aTime == null) return 1;
        if (bTime == null) return -1;
        return bTime.compareTo(aTime);
      });
    final pendingReqCount = ctrl.pendingFriendRequestsCount;
    final friendsCount = ctrl.connectedFriendsCount;
    final archivedCount = shelf.archivedCount > 0
        ? shelf.archivedCount
        : shelf.archivedThreads.length;

    // Confirmed friends from FriendsController / ChatShelfDto.contacts who do not yet have an active DM row in friendsAndRooms:
    final representedAccounts = <String>{
      for (final t in friendsAndRooms)
        if (t.peerAccount != null && t.peerAccount!.isNotEmpty) t.peerAccount!,
      for (final t in pinned)
        if (t.peerAccount != null && t.peerAccount!.isNotEmpty) t.peerAccount!,
    };
    final representedThreadIds = <String>{
      for (final t in friendsAndRooms) t.threadId,
      for (final t in pinned) t.threadId,
    };
    final q = ctrl.searchQuery.trim().toLowerCase();
    final directFriendContacts = [
      for (final f in ctrl.friends.friends)
        if (!representedAccounts.contains(f.account) &&
            (f.directThreadId == null ||
                !representedThreadIds.contains(f.directThreadId)) &&
            (q.isEmpty ||
                f.displayName.toLowerCase().contains(q) ||
                f.handle.toLowerCase().contains(q)))
          f,
    ];

    return Container(
      key: const ValueKey('chat-sidebar'),
      width: 264,
      decoration: BoxDecoration(
        color: c.surfaceSunk,
        border: Border(right: BorderSide(color: c.borderHairline)),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          _buildTopRail(context, c),
          if (_searchOpen)
            Padding(
              padding: const EdgeInsets.fromLTRB(10, 0, 10, 8),
              child: UiMixField(
                key: const ValueKey('chat-sidebar-search-field'),
                label: '',
                controller: _searchCtrl,
                leadingIcon: 'search',
                placeholder: 'Filter chats & people',
                clearable: true,
                onChanged: ctrl.setSearchQuery,
              ),
            ),
          Expanded(
            child: ListView(
              padding: const EdgeInsets.fromLTRB(8, 2, 8, 12),
              children: [
                Padding(
                  padding: const EdgeInsets.fromLTRB(2, 2, 2, 6),
                  child: UiSessionRow(
                    key: const ValueKey('sidebar-new-session-btn'),
                    icon: LucideIcons.plus,
                    title: 'New Session',
                    trailing: Text(
                      '⌘N',
                      style: UiType.textStyle(11, color: c.textMuted),
                    ),
                    onTap: () => unawaited(ctrl.createNewInoChat()),
                  ),
                ),
                if (favourites.isNotEmpty) ...[
                  const UiSidebarHeading('Favourites'),
                  _buildFavouritesStrip(c, favourites),
                ],
                if (pinned.isNotEmpty) ...[
                  const UiSidebarHeading('Pinned'),
                  for (final thread in pinned) _buildThreadRow(c, thread),
                ],
                if (today.isNotEmpty) ...[
                  UiSidebarHeading(
                    'Today',
                    action: _SidebarLinkAction(
                      key: const ValueKey('sidebar-clear-today-btn'),
                      label: 'Clear',
                      onTap: () => unawaited(ctrl.clearTodaySessions()),
                    ),
                  ),
                  for (final thread in today) _buildThreadRow(c, thread),
                ],
                UiSidebarHeading(
                  'Direct & Rooms',
                  action: UiMixIconButton(
                    key: const ValueKey('sidebar-add-friend-btn'),
                    icon: LucideIcons.plus,
                    tooltip: 'Add friend',
                    size: 24,
                    iconSize: 14,
                    onPressed: widget.onAddFriend,
                  ),
                ),
                for (final thread in friendsAndRooms)
                  _buildThreadRow(c, thread),
                for (final friend in directFriendContacts)
                  _buildFriendContactRow(c, friend),
                if (friendsAndRooms.isEmpty && directFriendContacts.isEmpty)
                  Padding(
                    padding: const EdgeInsets.fromLTRB(10, 2, 10, 8),
                    child: InkWell(
                      onTap: widget.onAddFriend,
                      borderRadius: BorderRadius.circular(UiRadius.xs),
                      child: Padding(
                        padding: const EdgeInsets.symmetric(vertical: 4),
                        child: Text(
                          'Add a friend or create a room…',
                          style: UiType.textStyle(12, color: c.textMuted),
                        ),
                      ),
                    ),
                  ),
              ],
            ),
          ),
          Container(height: 1, color: c.borderHairline),
          Padding(
            padding: const EdgeInsets.fromLTRB(8, 6, 8, 8),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              children: [
                UiSessionRow(
                  key: const ValueKey('sidebar-footer-people'),
                  icon: LucideIcons.users,
                  title: 'People & Friends',
                  active: ctrl.mode == ChatWorkspaceMode.people,
                  trailing: _buildFooterTrailing(
                    c,
                    count: friendsCount,
                    highlightCount: pendingReqCount,
                  ),
                  onTap: () => ctrl.openPeople(),
                ),
                const SizedBox(height: 2),
                UiSessionRow(
                  key: const ValueKey('sidebar-footer-history'),
                  icon: LucideIcons.history,
                  title: 'History',
                  active: ctrl.mode == ChatWorkspaceMode.history,
                  trailing: _buildFooterTrailing(c, count: archivedCount),
                  onTap: () => unawaited(ctrl.openHistory()),
                ),
              ],
            ),
          ),
        ],
      ),
    );
  }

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
            onPressed: () {
              setState(() {
                _searchOpen = !_searchOpen;
                if (!_searchOpen) {
                  _searchCtrl.clear();
                  widget.controller.setSearchQuery('');
                }
              });
            },
          ),
          const SizedBox(width: 4),
          PopupMenuButton<String>(
            key: const ValueKey('sidebar-new-menu'),
            tooltip: 'New',
            padding: EdgeInsets.zero,
            color: c.surfaceCard,
            surfaceTintColor: UiColors.transparent,
            shape: RoundedRectangleBorder(
              borderRadius: BorderRadius.circular(UiRadius.input),
              side: BorderSide(color: c.borderHairline),
            ),
            onSelected: (value) {
              switch (value) {
                case 'new-ino':
                  unawaited(widget.controller.createNewInoChat());
                case 'new-room':
                  widget.onCreateRoom();
                case 'add-friend':
                  widget.onAddFriend();
              }
            },
            itemBuilder: (_) => const [
              PopupMenuItem(
                value: 'new-ino',
                child: _MenuRow(
                  icon: LucideIcons.messageSquarePlus,
                  label: 'New Ino chat',
                ),
              ),
              PopupMenuItem(
                value: 'new-room',
                child: _MenuRow(
                  icon: LucideIcons.users,
                  label: 'New encrypted room',
                ),
              ),
            ],
            child: Container(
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
          setState(() => _renamingThreadId = null);
          unawaited(widget.controller.renameThread(thread.threadId, nextTitle));
        },
        onCancel: () => setState(() => _renamingThreadId = null),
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
          ? () => setState(() => _renamingThreadId = thread.threadId)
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
