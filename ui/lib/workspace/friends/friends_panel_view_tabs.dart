part of 'friends_panel_view.dart';

extension _FriendsPanelViewTabs on _FriendsPanelViewState {
  Widget _buildTabs(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final friendsCount = _controller.friends.length;
    final reqCount = _controller.totalRequestsCount;
    final codesCount = _controller.activeCodes.length;

    return Align(
      alignment: Alignment.centerLeft,
      child: SingleChildScrollView(
        scrollDirection: Axis.horizontal,
        child: Container(
          padding: const EdgeInsets.all(3),
          decoration: BoxDecoration(
            color: c.surfaceSunk,
            borderRadius: BorderRadius.circular(tokens.button),
            border: Border.all(color: c.borderInput),
          ),
          child: Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              _TabSegment(
                key: const ValueKey('friends-tab-connected'),
                label: 'Connected ($friendsCount)',
                selected: _controller.tab == FriendsTab.connected,
                onTap: () => _controller.setTab(FriendsTab.connected),
              ),
              _TabSegment(
                key: const ValueKey('friends-tab-requests'),
                label: 'Requests ($reqCount)',
                highlightCount: _controller.pendingIncomingCount,
                selected: _controller.tab == FriendsTab.requests,
                onTap: () => _controller.setTab(FriendsTab.requests),
              ),
              _TabSegment(
                key: const ValueKey('friends-tab-codes'),
                label: codesCount > 0
                    ? 'Friend codes ($codesCount)'
                    : 'Friend codes',
                selected: _controller.tab == FriendsTab.codes,
                onTap: () => _controller.setTab(FriendsTab.codes),
              ),
            ],
          ),
        ),
      ),
    );
  }

  Widget _buildLoadingSkeleton(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Container(
      key: const ValueKey('friends-loading-state'),
      padding: const EdgeInsets.all(18),
      decoration: BoxDecoration(
        color: c.surfaceCard,
        borderRadius: BorderRadius.circular(tokens.card),
        border: Border.all(color: c.borderHairline),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          WorkingSpinner(size: 15, color: c.textMuted),
          const SizedBox(width: 10),
          Text(
            'Loading your friends…',
            style: UiType.textStyle(13.5, color: c.textMuted),
          ),
        ],
      ),
    );
  }

  Widget _buildConnectedTab(BuildContext context, bool compact) {
    final allFriends = _controller.friends;
    if (allFriends.isEmpty) {
      return _EmptyPanel(
        key: const ValueKey('friends-empty-connected'),
        icon: LucideIcons.users,
        title: 'No connected friends yet',
        body: 'Add a friend by their @handle or share a 15-minute Friend Code to start an encrypted conversation.',
        actions: [
          UiMixButton.preset(
            label: 'Generate 15-min code',
            iconData: LucideIcons.keyRound,
            style: UiMixButtonStyle.secondary,
            compact: true,
            onPressed: () => unawaited(
              showShareFriendCodeSheet(context, controller: _controller),
            ),
          ),
          UiMixButton.preset(
            label: 'Add friend',
            iconData: LucideIcons.userPlus,
            style: UiMixButtonStyle.primary,
            compact: true,
            onPressed: () =>
                unawaited(showAddFriendSheet(context, controller: _controller)),
          ),
        ],
      );
    }

    final q = _searchQuery.trim().toLowerCase();
    final friends = q.isEmpty
        ? allFriends
        : allFriends
              .where(
                (f) =>
                    f.displayName.toLowerCase().contains(q) ||
                    f.handle.toLowerCase().contains(q) ||
                    f.account.toLowerCase().contains(q),
              )
              .toList(growable: false);

    if (friends.isEmpty) {
      return _EmptyPanel(
        key: const ValueKey('friends-empty-search'),
        icon: LucideIcons.searchX,
        title: 'No matching friends',
        body: 'No connected friends match "${_searchQuery.trim()}".',
        actions: [
          UiMixButton.preset(
            label: 'Clear search',
            style: UiMixButtonStyle.secondary,
            compact: true,
            onPressed: () {
              _searchCtrl.clear();
              // ignore: invalid_use_of_protected_member
              setState(() => _searchQuery = '');
            },
          ),
        ],
      );
    }

    return _PanelContainer(
      children: [
        for (var i = 0; i < friends.length; i++) ...[
          if (i > 0)
            Container(height: 1, color: UiColors.of(context).borderHairline),
          _ConnectedFriendRow(
            friend: friends[i],
            compact: compact,
            busy: _controller.mutating,
            onMessage: widget.onOpenThread == null
                ? null
                : () => widget.onOpenThread!(friends[i]),
            onAudioCall: widget.onStartAudioCall == null
                ? null
                : () => widget.onStartAudioCall!(friends[i]),
            onVideoCall: widget.onStartVideoCall == null
                ? null
                : () => widget.onStartVideoCall!(friends[i]),
            onUnfriend: () => unawaited(
              showUnfriendConfirmSheet(
                context,
                friend: friends[i],
                onConfirm: () => _controller.unfriend(friends[i].account),
              ),
            ),
          ),
        ],
      ],
    );
  }

  Widget _buildRequestsTab(BuildContext context, bool compact) {
    final incoming = _controller.incomingRequests;
    final outgoing = _controller.outgoingRequests;

    if (incoming.isEmpty && outgoing.isEmpty) {
      return _EmptyPanel(
        key: const ValueKey('friends-empty-requests'),
        icon: LucideIcons.mail,
        title: 'No pending requests',
        body: 'Incoming and outgoing @handle friend requests appear here until accepted or declined.',
        actions: [
          UiMixButton.preset(
            label: 'Add friend',
            iconData: LucideIcons.userPlus,
            style: UiMixButtonStyle.primary,
            compact: true,
            onPressed: () =>
                unawaited(showAddFriendSheet(context, controller: _controller)),
          ),
        ],
      );
    }

    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        if (incoming.isNotEmpty) ...[
          _GroupHeading(title: 'Incoming', count: incoming.length),
          _PanelContainer(
            children: [
              for (var i = 0; i < incoming.length; i++) ...[
                if (i > 0)
                  Container(
                    height: 1,
                    color: UiColors.of(context).borderHairline,
                  ),
                _IncomingRequestRow(
                  request: incoming[i],
                  compact: compact,
                  busy: _controller.mutating,
                  onAccept: () => unawaited(
                    _controller.acceptRequest(incoming[i].requestId),
                  ),
                  onDecline: () => unawaited(
                    _controller.declineRequest(incoming[i].requestId),
                  ),
                ),
              ],
            ],
          ),
          if (outgoing.isNotEmpty) const SizedBox(height: 20),
        ],
        if (outgoing.isNotEmpty) ...[
          _GroupHeading(title: 'Outgoing', count: outgoing.length),
          _PanelContainer(
            children: [
              for (var i = 0; i < outgoing.length; i++) ...[
                if (i > 0)
                  Container(
                    height: 1,
                    color: UiColors.of(context).borderHairline,
                  ),
                _OutgoingRequestRow(
                  request: outgoing[i],
                  busy: _controller.mutating,
                  onCancel: () => unawaited(
                    _controller.cancelRequest(outgoing[i].requestId),
                  ),
                ),
              ],
            ],
          ),
        ],
      ],
    );
  }
}
