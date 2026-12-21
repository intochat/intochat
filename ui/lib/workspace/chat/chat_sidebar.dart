import 'dart:async';

import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';
import 'package:naked_ui/naked_ui.dart';

import '../../desktop/bar/account_profile_button.dart';
import '../../intochat_os_flutter.dart' hide Focus;
import '../../src/composition/brain_session_controller.dart';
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
    this.isGuest = false,
    this.onOpenSettings,
    this.onOpenApiKeys,
    this.onOpenPalette,
    this.onOpenProfile,
    this.onDownloadApps,
    this.onSaveBrain,
    this.onSignOut,
    this.onSelectBrain,
  });

  final ChatWorkspaceController controller;
  final VoidCallback onHideSidebar;
  final VoidCallback onAddFriend;
  final VoidCallback onCreateRoom;
  final String? activeCallThreadId;
  final bool isGuest;
  final VoidCallback? onOpenSettings;
  final VoidCallback? onOpenApiKeys;
  final VoidCallback? onOpenPalette;
  final VoidCallback? onOpenProfile;
  final VoidCallback? onDownloadApps;
  final VoidCallback? onSaveBrain;
  final VoidCallback? onSignOut;
  final Future<void> Function(String brainId)? onSelectBrain;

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

  List<ChatShelfThreadDto> _sortToday(List<ChatShelfThreadDto> items) =>
      List<ChatShelfThreadDto>.of(_filter(items))..sort((a, b) {
        final aTime = a.updatedAt;
        final bTime = b.updatedAt;
        if (aTime == null && bTime == null) return 0;
        if (aTime == null) return 1;
        if (bTime == null) return -1;
        return bTime.compareTo(aTime);
      });

  List<FriendEntryDto> _filterUnrepresentedFriends(
    List<ChatShelfThreadDto> friendsAndRooms,
    List<ChatShelfThreadDto> pinned,
  ) {
    final representedAccounts = <String>{
      for (final t in [...friendsAndRooms, ...pinned])
        if (t.peerAccount != null && t.peerAccount!.isNotEmpty) t.peerAccount!,
    };
    final representedThreadIds = <String>{
      for (final t in [...friendsAndRooms, ...pinned]) t.threadId,
    };
    final q = widget.controller.searchQuery.trim().toLowerCase();
    return [
      for (final f in widget.controller.friends.friends)
        if (!representedAccounts.contains(f.account) &&
            (f.directThreadId == null ||
                !representedThreadIds.contains(f.directThreadId)) &&
            (q.isEmpty ||
                f.displayName.toLowerCase().contains(q) ||
                f.handle.toLowerCase().contains(q)))
          f,
    ];
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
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
          if (_searchOpen) _buildSearchBox(),
          Expanded(child: _buildSidebarScrollView(c)),
          Container(height: 1, color: c.borderHairline),
          _buildFooterSection(context, c),
        ],
      ),
    );
  }

  Widget _buildSearchBox() => Padding(
    padding: const EdgeInsets.fromLTRB(10, 0, 10, 8),
    child: UiMixField(
      key: const ValueKey('chat-sidebar-search-field'),
      label: '',
      controller: _searchCtrl,
      leadingIcon: 'search',
      placeholder: 'Filter chats & people',
      clearable: true,
      onChanged: widget.controller.setSearchQuery,
    ),
  );

  Widget _buildSidebarScrollView(UiColors c) {
    final ctrl = widget.controller;
    final shelf = ctrl.shelf;
    final favourites = _filter(shelf.favourites);
    final pinned = _filter(shelf.pinnedInoThreads);
    final friendsAndRooms = _filter(shelf.friendsAndRooms);
    final today = _sortToday(shelf.todayInoSessions);
    final directContacts = _filterUnrepresentedFriends(friendsAndRooms, pinned);
    return ListView(
      padding: const EdgeInsets.fromLTRB(8, 2, 8, 12),
      children: [
        _buildNewSessionButton(c, ctrl),
        if (favourites.isNotEmpty) ...[
          const UiSidebarHeading('Favourites'),
          _buildFavouritesStrip(c, favourites),
        ],
        if (pinned.isNotEmpty) ...[
          const UiSidebarHeading('Pinned'),
          for (final thread in pinned) _buildThreadRow(c, thread),
        ],
        if (today.isNotEmpty) ..._buildTodaySection(c, ctrl, today),
        _buildDirectHeading(),
        for (final thread in friendsAndRooms) _buildThreadRow(c, thread),
        for (final friend in directContacts) _buildFriendContactRow(c, friend),
        if (friendsAndRooms.isEmpty && directContacts.isEmpty)
          _buildEmptyFriendsHint(c),
      ],
    );
  }

  Widget _buildNewSessionButton(UiColors c, ChatWorkspaceController ctrl) =>
      Padding(
        padding: const EdgeInsets.fromLTRB(2, 2, 2, 6),
        child: UiSessionRow(
          key: const ValueKey('sidebar-new-session-btn'),
          icon: LucideIcons.plus,
          title: 'New Session',
          trailing: Text('⌘N', style: UiType.textStyle(11, color: c.textMuted)),
          onTap: () => unawaited(ctrl.createNewInoChat()),
        ),
      );

  List<Widget> _buildTodaySection(
    UiColors c,
    ChatWorkspaceController ctrl,
    List<ChatShelfThreadDto> today,
  ) => [
    UiSidebarHeading(
      'Today',
      action: _SidebarLinkAction(
        key: const ValueKey('sidebar-clear-today-btn'),
        label: 'Clear',
        onTap: () => unawaited(ctrl.clearTodaySessions()),
      ),
    ),
    for (final thread in today) _buildThreadRow(c, thread),
  ];

  Widget _buildDirectHeading() => UiSidebarHeading(
    'Direct & Rooms',
    action: UiMixIconButton(
      key: const ValueKey('sidebar-add-friend-btn'),
      icon: LucideIcons.plus,
      tooltip: 'Add friend',
      size: 24,
      iconSize: 14,
      onPressed: widget.onAddFriend,
    ),
  );

  Widget _buildEmptyFriendsHint(UiColors c) => Padding(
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
  );

  Widget _buildFooterSection(BuildContext context, UiColors c) => Padding(
    padding: const EdgeInsets.fromLTRB(8, 6, 8, 8),
    child: Column(
      mainAxisSize: MainAxisSize.min,
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        _buildPeopleFooterRow(c),
        const SizedBox(height: 2),
        _buildHistoryFooterRow(c),
        const SizedBox(height: 6),
        Container(
          key: const ValueKey('sidebar-footer-account'),
          alignment: Alignment.centerLeft,
          child: _buildAccountProfileButton(context),
        ),
      ],
    ),
  );

  Widget _buildPeopleFooterRow(UiColors c) {
    final ctrl = widget.controller;
    return UiSessionRow(
      key: const ValueKey('sidebar-footer-people'),
      icon: LucideIcons.users,
      title: 'People & Friends',
      active: ctrl.mode == ChatWorkspaceMode.people,
      trailing: _buildFooterTrailing(
        c,
        count: ctrl.connectedFriendsCount,
        highlightCount: ctrl.pendingFriendRequestsCount,
      ),
      onTap: () => ctrl.openPeople(),
    );
  }

  Widget _buildHistoryFooterRow(UiColors c) {
    final ctrl = widget.controller;
    final archivedCount = ctrl.shelf.archivedCount > 0
        ? ctrl.shelf.archivedCount
        : ctrl.shelf.archivedThreads.length;
    return UiSessionRow(
      key: const ValueKey('sidebar-footer-history'),
      icon: LucideIcons.history,
      title: 'History',
      active: ctrl.mode == ChatWorkspaceMode.history,
      trailing: _buildFooterTrailing(c, count: archivedCount),
      onTap: () => unawaited(ctrl.openHistory()),
    );
  }

  Widget _buildAccountProfileButton(BuildContext context) {
    final session = BrainSessionScope.maybeOf(context);
    final client = session?.client;
    final openSettings = widget.onOpenSettings ?? () {};
    return AccountProfileButton(
      displayName: session?.profileDisplayName ?? client?.displayName,
      email: client?.email,
      avatarUrl: session?.profileAvatarUrl ?? client?.avatarUrl,
      principalId: client?.principalId,
      activeBrainId: session?.brainId ?? client?.defaultBrainId,
      isGuest: widget.isGuest || (client?.isGuestSession ?? false),
      loadBrains: client?.listBrains,
      onSelectBrain: widget.onSelectBrain,
      onOpenProfile: widget.onOpenProfile,
      onOpenSettings: openSettings,
      onOpenApiKeys: widget.onOpenApiKeys ?? openSettings,
      onOpenPalette: widget.onOpenPalette ?? () {},
      onDownloadApps: widget.onDownloadApps,
      onSaveBrain: widget.onSaveBrain,
      onSignOut: widget.onSignOut,
    );
  }
}
