import 'dart:async';

import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';
import 'package:naked_ui/naked_ui.dart';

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
part 'chat_sidebar_rows.dart';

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
  final _newMenuCtrl = MenuController();
  String? _renamingThreadId;

  @override
  void dispose() {
    _searchCtrl.dispose();
    super.dispose();
  }

  void _toggleSearch() {
    setState(() {
      _searchOpen = !_searchOpen;
      if (!_searchOpen) {
        _searchCtrl.clear();
        widget.controller.setSearchQuery('');
      }
    });
  }

  void _setRenamingThreadId(String? threadId) {
    setState(() => _renamingThreadId = threadId);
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
                    child: MouseRegion(
                      cursor: SystemMouseCursors.click,
                      child: GestureDetector(
                        onTap: widget.onAddFriend,
                        child: Padding(
                          padding: const EdgeInsets.symmetric(vertical: 4),
                          child: Text(
                            'Add a friend or create a room…',
                            style: UiType.textStyle(12, color: c.textMuted),
                          ),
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
}
