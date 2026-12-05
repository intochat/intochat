import 'dart:async';

import 'package:flutter/material.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../src/design/patterns/session_patterns.dart';
import '../../src/design/patterns/ui_avatar.dart';
import '../../src/primitives/display_primitives.dart';
import '../../src/primitives/field.dart';
import '../../src/primitives/icon_button.dart';
import '../../src/theme/ui_colors.dart';
import '../../src/theme/ui_shadows.dart';
import '../../src/theme/ui_theme.dart';
import '../../src/theme/ui_tokens.dart';
import '../friends/friends_controller.dart';
import 'chat_workspace_client.dart';
import 'chat_workspace_controller.dart';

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
    final today = _filter(shelf.todayInoSessions);
    final pendingReqCount = ctrl.pendingFriendRequestsCount;
    final friendsCount = ctrl.connectedFriendsCount;
    final archivedCount = shelf.archivedCount > 0
        ? shelf.archivedCount
        : shelf.archivedThreads.length;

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
                if (favourites.isNotEmpty) ...[
                  const UiSidebarHeading('Favourites'),
                  _buildFavouritesStrip(c, favourites),
                ],
                if (pinned.isNotEmpty) ...[
                  const UiSidebarHeading('Pinned'),
                  for (final thread in pinned) _buildThreadRow(c, thread),
                ],
                UiSidebarHeading(
                  'Friends & Rooms',
                  action: Row(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      if (pendingReqCount > 0)
                        Padding(
                          padding: const EdgeInsets.only(right: 4),
                          child: _PendingRequestsBadge(
                            count: pendingReqCount,
                            onTap: () =>
                                ctrl.openPeople(tab: FriendsTab.requests),
                          ),
                        ),
                      UiMixIconButton(
                        key: const ValueKey('sidebar-add-friend-btn'),
                        icon: LucideIcons.plus,
                        tooltip: 'Add friend',
                        size: 24,
                        iconSize: 14,
                        onPressed: widget.onAddFriend,
                      ),
                    ],
                  ),
                ),
                if (friendsAndRooms.isEmpty)
                  _EmptyFriendsHint(
                    onAddFriend: widget.onAddFriend,
                    onOpenPeople: () => ctrl.openPeople(),
                  )
                else
                  for (final thread in friendsAndRooms)
                    _buildThreadRow(c, thread),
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
              ],
            ),
          ),
          Container(height: 1, color: c.borderHairline),
          Padding(
            padding: const EdgeInsets.fromLTRB(8, 6, 8, 8),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              children: [
                _FooterNavRow(
                  key: const ValueKey('sidebar-footer-people'),
                  icon: LucideIcons.users,
                  label: 'People & Friends',
                  selected: ctrl.mode == ChatWorkspaceMode.people,
                  count: friendsCount,
                  highlightCount: pendingReqCount,
                  onTap: () => ctrl.openPeople(),
                ),
                const SizedBox(height: 2),
                _FooterNavRow(
                  key: const ValueKey('sidebar-footer-history'),
                  icon: LucideIcons.history,
                  label: 'History',
                  selected: ctrl.mode == ChatWorkspaceMode.history,
                  count: archivedCount,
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
              PopupMenuItem(
                value: 'add-friend',
                child: _MenuRow(
                  icon: LucideIcons.userPlus,
                  label: 'Add friend / Friend code',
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

  Widget _buildFavouritesStrip(UiColors c, List<ChatShelfThreadDto> favourites) {
    final visible = favourites.take(4).toList();
    return Padding(
      padding: const EdgeInsets.fromLTRB(4, 4, 4, 6),
      child: Row(
        children: [
          for (var i = 0; i < visible.length; i++) ...[
            if (i > 0) const SizedBox(width: 6),
            Expanded(
              child: _FavouriteTile(
                thread: visible[i],
                selected:
                    widget.controller.mode == ChatWorkspaceMode.thread &&
                    widget.controller.activeThreadId == visible[i].threadId,
                onTap: () =>
                    unawaited(widget.controller.selectThread(visible[i].threadId)),
              ),
            ),
          ],
        ],
      ),
    );
  }

  Widget _buildThreadRow(UiColors c, ChatShelfThreadDto thread) {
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
    } else if (thread.pinned && !thread.isMain) {
      trailing = Icon(LucideIcons.pin, size: 12, color: c.textMuted);
    }

    return _SidebarThreadItem(
      key: ValueKey('sidebar-thread:${thread.threadId}'),
      title: thread.title,
      preview: thread.preview,
      leading: leading,
      active: selected,
      unread: thread.unreadCount,
      working: thread.working,
      trailing: trailing,
      onTap: () => unawaited(widget.controller.selectThread(thread.threadId)),
    );
  }
}

class _SidebarThreadItem extends StatefulWidget {
  const _SidebarThreadItem({
    super.key,
    required this.title,
    required this.leading,
    this.preview,
    this.active = false,
    this.unread = 0,
    this.working = false,
    this.trailing,
    this.onTap,
  });

  final String title;
  final Widget leading;
  final String? preview;
  final bool active;
  final int unread;
  final bool working;
  final Widget? trailing;
  final VoidCallback? onTap;

  @override
  State<_SidebarThreadItem> createState() => _SidebarThreadItemState();
}

class _SidebarThreadItemState extends State<_SidebarThreadItem> {
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final preview = widget.preview?.trim();
    final hasPreview = preview != null && preview.isNotEmpty;
    final active = widget.active;

    return Semantics(
      button: true,
      selected: active,
      label: hasPreview ? '${widget.title}, $preview' : widget.title,
      child: MouseRegion(
        cursor: SystemMouseCursors.click,
        onEnter: (_) => setState(() => _hover = true),
        onExit: (_) => setState(() => _hover = false),
        child: GestureDetector(
          behavior: HitTestBehavior.opaque,
          onTap: widget.onTap,
          child: AnimatedContainer(
            duration: UiMotionTokens.fast,
            constraints: BoxConstraints(minHeight: hasPreview ? 46 : 34),
            margin: const EdgeInsets.symmetric(vertical: 1),
            padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 4),
            decoration: BoxDecoration(
              color: active
                  ? c.surfaceCard
                  : (_hover ? c.hoverOverlay : UiColors.transparent),
              borderRadius: BorderRadius.circular(UiRadius.sm),
              border: active ? Border.all(color: c.borderHairline) : null,
              boxShadow: active ? UiShadows.sm(c) : null,
            ),
            child: Row(
              children: [
                widget.leading,
                const SizedBox(width: 9),
                Expanded(
                  child: Column(
                    mainAxisSize: MainAxisSize.min,
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text(
                        widget.title,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: UiType.textStyle(
                          13,
                          weight: active || widget.unread > 0
                              ? FontWeight.w600
                              : FontWeight.w500,
                          color: active ? c.textStrong : c.textBody,
                        ),
                      ),
                      if (hasPreview)
                        Text(
                          preview,
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: UiType.textStyle(12, color: c.textMuted),
                        ),
                    ],
                  ),
                ),
                if (widget.working)
                  Padding(
                    padding: const EdgeInsets.only(left: 6),
                    child: WorkingSpinner(size: 12, color: c.working),
                  )
                else if (widget.unread > 0)
                  Padding(
                    padding: const EdgeInsets.only(left: 6),
                    child: Text(
                      '${widget.unread}',
                      style: UiType.tabularStyle(
                        12,
                        weight: FontWeight.w600,
                        color: c.accent,
                      ),
                    ),
                  )
                else if (widget.trailing != null)
                  Padding(
                    padding: const EdgeInsets.only(left: 6),
                    child: widget.trailing,
                  ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}

class _FavouriteTile extends StatelessWidget {
  const _FavouriteTile({
    required this.thread,
    required this.selected,
    required this.onTap,
  });

  final ChatShelfThreadDto thread;
  final bool selected;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return InkWell(
      onTap: onTap,
      borderRadius: BorderRadius.circular(UiRadius.sm),
      child: Container(
        padding: const EdgeInsets.symmetric(vertical: 6, horizontal: 4),
        decoration: BoxDecoration(
          color: selected ? c.surfaceCard : UiColors.transparent,
          borderRadius: BorderRadius.circular(UiRadius.sm),
          border: Border.all(
            color: selected ? c.borderHairline : UiColors.transparent,
          ),
        ),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            if (thread.isMain)
              const UiInoTile(size: 28)
            else
              UiAvatar(name: thread.title, size: 28),
            const SizedBox(height: 4),
            Text(
              thread.title,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
              textAlign: TextAlign.center,
              style: UiType.textStyle(
                11.5,
                weight: FontWeight.w500,
                color: selected ? c.textStrong : c.textMuted,
              ),
            ),
          ],
        ),
      ),
    );
  }
}

class _PendingRequestsBadge extends StatelessWidget {
  const _PendingRequestsBadge({required this.count, required this.onTap});

  final int count;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return InkWell(
      key: const ValueKey('sidebar-pending-requests-badge'),
      onTap: onTap,
      borderRadius: BorderRadius.circular(UiRadius.pill),
      child: Container(
        padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 2),
        decoration: BoxDecoration(
          color: c.accentTint,
          borderRadius: BorderRadius.circular(UiRadius.pill),
        ),
        child: Text(
          '$count',
          style: UiType.tabularStyle(
            11.5,
            weight: FontWeight.w700,
            color: c.accent,
          ),
        ),
      ),
    );
  }
}

class _EmptyFriendsHint extends StatelessWidget {
  const _EmptyFriendsHint({
    required this.onAddFriend,
    required this.onOpenPeople,
  });

  final VoidCallback onAddFriend;
  final VoidCallback onOpenPeople;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Padding(
      padding: const EdgeInsets.fromLTRB(8, 4, 8, 8),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        mainAxisSize: MainAxisSize.min,
        children: [
          Text(
            'Add a friend by @handle or 15-minute code to start an encrypted chat.',
            style: UiType.textStyle(12, color: c.textMuted, height: 1.4),
          ),
          const SizedBox(height: 6),
          InkWell(
            onTap: onAddFriend,
            borderRadius: BorderRadius.circular(UiRadius.xs),
            child: Padding(
              padding: const EdgeInsets.symmetric(vertical: 2),
              child: Text(
                'Add friend…',
                style: UiType.textStyle(
                  12.5,
                  weight: FontWeight.w600,
                  color: c.accent,
                ),
              ),
            ),
          ),
        ],
      ),
    );
  }
}

class _SidebarLinkAction extends StatelessWidget {
  const _SidebarLinkAction({
    super.key,
    required this.label,
    required this.onTap,
  });

  final String label;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return InkWell(
      onTap: onTap,
      borderRadius: BorderRadius.circular(UiRadius.xs),
      child: Padding(
        padding: const EdgeInsets.symmetric(horizontal: 4, vertical: 2),
        child: Text(
          label,
          style: UiType.textStyle(
            12,
            weight: FontWeight.w500,
            color: c.textMuted,
          ),
        ),
      ),
    );
  }
}

class _FooterNavRow extends StatefulWidget {
  const _FooterNavRow({
    super.key,
    required this.icon,
    required this.label,
    required this.selected,
    required this.count,
    this.highlightCount = 0,
    required this.onTap,
  });

  final IconData icon;
  final String label;
  final bool selected;
  final int count;
  final int highlightCount;
  final VoidCallback onTap;

  @override
  State<_FooterNavRow> createState() => _FooterNavRowState();
}

class _FooterNavRowState extends State<_FooterNavRow> {
  bool _hover = false;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final selected = widget.selected;
    return MouseRegion(
      cursor: SystemMouseCursors.click,
      onEnter: (_) => setState(() => _hover = true),
      onExit: (_) => setState(() => _hover = false),
      child: GestureDetector(
        behavior: HitTestBehavior.opaque,
        onTap: widget.onTap,
        child: AnimatedContainer(
          duration: UiMotionTokens.fast,
          height: 34,
          padding: const EdgeInsets.symmetric(horizontal: 8),
          decoration: BoxDecoration(
            color: selected
                ? c.surfaceCard
                : (_hover ? c.hoverOverlay : UiColors.transparent),
            borderRadius: BorderRadius.circular(UiRadius.sm),
            border: selected ? Border.all(color: c.borderHairline) : null,
            boxShadow: selected ? UiShadows.sm(c) : null,
          ),
          child: Row(
            children: [
              Icon(
                widget.icon,
                size: 15,
                color: selected ? c.textStrong : c.textMuted,
              ),
              const SizedBox(width: 9),
              Expanded(
                child: Text(
                  widget.label,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(
                    13,
                    weight: selected ? FontWeight.w600 : FontWeight.w500,
                    color: selected ? c.textStrong : c.textBody,
                  ),
                ),
              ),
              if (widget.highlightCount > 0)
                Container(
                  padding: const EdgeInsets.symmetric(
                    horizontal: 6,
                    vertical: 1,
                  ),
                  decoration: BoxDecoration(
                    color: c.accentTint,
                    borderRadius: BorderRadius.circular(UiRadius.pill),
                  ),
                  child: Text(
                    '${widget.highlightCount}',
                    style: UiType.tabularStyle(
                      11.5,
                      weight: FontWeight.w700,
                      color: c.accent,
                    ),
                  ),
                )
              else if (widget.count > 0)
                Text(
                  '${widget.count}',
                  style: UiType.tabularStyle(12, color: c.textMuted),
                ),
            ],
          ),
        ),
      ),
    );
  }
}

class _MenuRow extends StatelessWidget {
  const _MenuRow({required this.icon, required this.label});

  final IconData icon;
  final String label;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Row(
      mainAxisSize: MainAxisSize.min,
      children: [
        Icon(icon, size: 15, color: c.textMuted),
        const SizedBox(width: 10),
        Text(
          label,
          style: UiType.textStyle(13, color: c.textStrong),
        ),
      ],
    );
  }
}
