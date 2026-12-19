import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../src/composition/brain_session_controller.dart';
import '../../src/design/patterns/ui_avatar.dart';
import '../../src/design/patterns/ui_error_banner.dart';
import '../../src/primitives/primitives.dart';
import '../../src/theme/colors/ui_colors.dart';
import '../../src/theme/tokens/ui_shadows.dart';
import '../../src/theme/mix/ui_theme.dart';
import '../../src/theme/tokens/ui_tokens.dart';
import '../profile/personal_profile_sheet.dart';
import 'friends_client.dart';
import 'friends_controller.dart';
import 'friends_sheets.dart';

part 'friends_panel_rows.dart';
part 'friends_panel_chrome.dart';

/// Native Warm Ink & Paper Friends workspace view (`DESIGN.md §15.7`).
///
/// Centred 760px column on `surfacePage` designed to mount standalone in
/// `LiveDesktopShell` (P1) and directly inside `ChatWorkspaceWindow` (P2).
class FriendsPanelView extends StatefulWidget {
  const FriendsPanelView({
    super.key,
    this.session,
    this.client,
    this.controller,
    this.onOpenThread,
    this.onStartAudioCall,
    this.onStartVideoCall,
    this.onToast,
  }) : assert(
         session != null || client != null || controller != null,
         'Provide session, client, or controller.',
       );

  final BrainSessionController? session;
  final FriendsClient? client;
  final FriendsController? controller;
  final ValueChanged<FriendEntryDto>? onOpenThread;
  final ValueChanged<FriendEntryDto>? onStartAudioCall;
  final ValueChanged<FriendEntryDto>? onStartVideoCall;
  final ValueChanged<String>? onToast;

  @override
  State<FriendsPanelView> createState() => _FriendsPanelViewState();
}

class _FriendsPanelViewState extends State<FriendsPanelView> {
  late final FriendsController _controller;
  late final bool _ownsController;
  final _inlineRedeemCtrl = TextEditingController();
  final _searchCtrl = TextEditingController();
  String _searchQuery = '';
  bool _searchOpen = false;
  String? _inlineRedeemError;
  String? _copiedCode;

  @override
  void initState() {
    super.initState();
    if (widget.controller != null) {
      _controller = widget.controller!;
      _ownsController = false;
    } else {
      final client =
          widget.client ?? BrainFriendsClient(session: widget.session!);
      _controller = FriendsController(client: client);
      _ownsController = true;
      unawaited(_controller.initialize());
    }
  }

  @override
  void dispose() {
    _inlineRedeemCtrl.dispose();
    _searchCtrl.dispose();
    if (_ownsController) {
      _controller.dispose();
    }
    super.dispose();
  }

  void _openMyProfile(BuildContext context) {
    final session = widget.session ?? BrainSessionScope.readOf(context);
    unawaited(
      showPersonalProfileDialog(
        context,
        session: session,
        friendsClient: widget.client,
        onProfileUpdated: (_) {
          unawaited(_controller.refresh());
          unawaited(session?.refreshPersonalProfile());
        },
      ),
    );
  }

  Future<void> _copyCode(String code) async {
    await Clipboard.setData(ClipboardData(text: code));
    if (!mounted) return;
    setState(() => _copiedCode = code);
    widget.onToast?.call('Friend code copied.');
    Future<void>.delayed(const Duration(seconds: 2), () {
      if (mounted && _copiedCode == code) {
        setState(() => _copiedCode = null);
      }
    });
  }

  Future<void> _redeemInline() async {
    final raw = _inlineRedeemCtrl.text.trim();
    if (raw.isEmpty) {
      setState(() => _inlineRedeemError = 'Enter a 12-character Friend Code.');
      return;
    }
    setState(() => _inlineRedeemError = null);
    final friend = await _controller.redeemCode(raw);
    if (friend != null && mounted) {
      _inlineRedeemCtrl.clear();
      widget.onToast?.call('Connected with ${friend.displayName}.');
    }
  }

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return ColoredBox(
      color: c.surfacePage,
      child: ListenableBuilder(
        listenable: _controller,
        builder: (context, _) => LayoutBuilder(
          builder: (context, constraints) {
            final compact =
                constraints.hasBoundedWidth && constraints.maxWidth < 580;
            final horizontalPad = compact ? 16.0 : 32.0;

            return SingleChildScrollView(
              padding: EdgeInsets.fromLTRB(
                horizontalPad,
                compact ? 20 : 28,
                horizontalPad,
                32,
              ),
              child: Center(
                child: ConstrainedBox(
                  constraints: const BoxConstraints(maxWidth: 760),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      _buildHeader(context, compact),
                      if (_controller.error != null) ...[
                        const SizedBox(height: 14),
                        UiErrorBanner(
                          key: const ValueKey('friends-panel-error'),
                          error: _controller.error!,
                          margin: EdgeInsets.zero,
                          detailsTitle: 'Friends diagnostics',
                          onRetry: _controller.loading
                              ? null
                              : () => unawaited(_controller.refresh()),
                          onDismiss: _controller.dismissError,
                        ),
                      ],
                      if (_controller.notice != null) ...[
                        const SizedBox(height: 12),
                        _NoticeStrip(
                          message: _controller.notice!,
                          onDismiss: _controller.dismissNotice,
                        ),
                      ],
                      const SizedBox(height: 20),
                      _buildTabs(context),
                      if (_searchOpen &&
                          _controller.tab != FriendsTab.codes) ...[
                        const SizedBox(height: 12),
                        UiMixField(
                          fieldKey: const ValueKey('friends-search-input'),
                          label: '',
                          controller: _searchCtrl,
                          placeholder: 'Search friends by name or @handle…',
                          leadingIcon: 'search',
                          clearable: true,
                          autofocus: true,
                          onChanged: (v) => setState(() => _searchQuery = v),
                        ),
                      ],
                      const SizedBox(height: 16),
                      if (_controller.loading && !_controller.initialized)
                        _buildLoadingSkeleton(context)
                      else
                        switch (_controller.tab) {
                          FriendsTab.connected => _buildConnectedTab(
                            context,
                            compact,
                          ),
                          FriendsTab.requests => _buildRequestsTab(
                            context,
                            compact,
                          ),
                          FriendsTab.codes => _buildCodesTab(context, compact),
                        },
                    ],
                  ),
                ),
              ),
            );
          },
        ),
      ),
    );
  }

  Widget _buildHeader(BuildContext context, bool compact) {
    final c = UiColors.of(context);
    final ownHandle = _controller.directory.ownHandle;
    return Wrap(
      alignment: WrapAlignment.spaceBetween,
      crossAxisAlignment: WrapCrossAlignment.center,
      spacing: 16,
      runSpacing: 12,
      children: [
        ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 460),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            mainAxisSize: MainAxisSize.min,
            children: [
              Row(
                mainAxisSize: MainAxisSize.min,
                children: [
                  Text(
                    'Friends',
                    style: UiType.displayStyle(
                      28,
                      weight: FontWeight.w800,
                      color: c.textStrong,
                    ),
                  ),
                  if (ownHandle.isNotEmpty) ...[
                    const SizedBox(width: 10),
                    Tooltip(
                      message: 'View & edit your profile & posts',
                      child: InkWell(
                        key: const ValueKey('friends-own-handle-pill'),
                        onTap: () => _openMyProfile(context),
                        borderRadius: BorderRadius.circular(UiRadius.xs),
                        child: Container(
                          padding: const EdgeInsets.symmetric(
                            horizontal: 8,
                            vertical: 3,
                          ),
                          decoration: BoxDecoration(
                            color: c.surfaceSunk,
                            borderRadius: BorderRadius.circular(UiRadius.xs),
                            border: Border.all(color: c.borderHairline),
                          ),
                          child: Text(
                            '@$ownHandle',
                            style: UiType.tabularStyle(
                              12,
                              weight: FontWeight.w600,
                              color: c.accent,
                            ),
                          ),
                        ),
                      ),
                    ),
                  ],
                ],
              ),
              const SizedBox(height: 4),
              Text(
                'End-to-end encrypted messaging and calls across brains.',
                style: UiType.textStyle(14, color: c.textMuted, height: 1.4),
              ),
            ],
          ),
        ),
        Wrap(
          spacing: 8,
          runSpacing: 8,
          crossAxisAlignment: WrapCrossAlignment.center,
          children: [
            UiMixIconButton(
              key: const ValueKey('friends-search-toggle'),
              icon: LucideIcons.search,
              tooltip: _searchOpen ? 'Hide search' : 'Search friends',
              onPressed: () => setState(() {
                _searchOpen = !_searchOpen;
                if (!_searchOpen) {
                  _searchCtrl.clear();
                  _searchQuery = '';
                }
              }),
            ),
            UiMixIconButton(
              key: const ValueKey('friends-refresh-btn'),
              icon: LucideIcons.refreshCw,
              tooltip: 'Refresh friends',
              onPressed: _controller.loading
                  ? null
                  : () => unawaited(_controller.refresh()),
            ),
            UiMixButton.preset(
              key: const ValueKey('friends-my-profile-btn'),
              label: 'My Profile & Posts',
              iconData: LucideIcons.userRound,
              style: UiMixButtonStyle.secondary,
              compact: compact,
              onPressed: () => _openMyProfile(context),
            ),
            UiMixButton.preset(
              key: const ValueKey('friends-code-btn'),
              label: 'Friend code',
              iconData: LucideIcons.keyRound,
              style: UiMixButtonStyle.secondary,
              compact: compact,
              onPressed: () => unawaited(
                showShareFriendCodeSheet(context, controller: _controller),
              ),
            ),
            UiMixButton.preset(
              key: const ValueKey('friends-add-btn'),
              label: 'Add friend',
              iconData: LucideIcons.userPlus,
              style: UiMixButtonStyle.primary,
              compact: compact,
              onPressed: () => unawaited(
                showAddFriendSheet(context, controller: _controller),
              ),
            ),
          ],
        ),
      ],
    );
  }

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

  Widget _buildCodesTab(BuildContext context, bool compact) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    final codes = _controller.activeCodes;

    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        _GroupHeading(title: 'Share a 15-minute code', count: codes.length),
        Container(
          padding: const EdgeInsets.all(18),
          decoration: BoxDecoration(
            color: c.surfaceCard,
            borderRadius: BorderRadius.circular(tokens.card),
            border: Border.all(color: c.borderHairline),
          ),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Wrap(
                alignment: WrapAlignment.spaceBetween,
                crossAxisAlignment: WrapCrossAlignment.center,
                spacing: 12,
                runSpacing: 10,
                children: [
                  ConstrainedBox(
                    constraints: const BoxConstraints(maxWidth: 440),
                    child: Text(
                      'Generate a single-use code that expires in 15 minutes. No @handle required.',
                      style: UiType.textStyle(
                        13.5,
                        color: c.textMuted,
                        height: 1.4,
                      ),
                    ),
                  ),
                  UiMixButton.preset(
                    key: const ValueKey('codes-tab-generate-btn'),
                    label: _controller.mutating
                        ? 'Generating…'
                        : 'Generate 15-min code',
                    iconData: LucideIcons.keyRound,
                    style: UiMixButtonStyle.primary,
                    compact: compact,
                    onPressed: _controller.mutating
                        ? null
                        : () => unawaited(_controller.mintShortCode()),
                  ),
                ],
              ),
              if (codes.isNotEmpty) ...[
                const SizedBox(height: 14),
                for (var i = 0; i < codes.length; i++) ...[
                  if (i > 0) const SizedBox(height: 10),
                  _ActiveCodeCard(
                    code: codes[i],
                    remainingText: _controller.formatRemaining(codes[i]),
                    copied: _copiedCode == codes[i].code,
                    busy: _controller.mutating,
                    onCopy: () => unawaited(_copyCode(codes[i].code)),
                    onRevoke: () =>
                        unawaited(_controller.revokeCode(codes[i].code)),
                  ),
                ],
              ],
            ],
          ),
        ),
        const SizedBox(height: 20),
        const _GroupHeading(title: 'Redeem a code'),
        Container(
          padding: const EdgeInsets.all(18),
          decoration: BoxDecoration(
            color: c.surfaceCard,
            borderRadius: BorderRadius.circular(tokens.card),
            border: Border.all(color: c.borderHairline),
          ),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Text(
                'Have a code from someone else? Paste it below to connect immediately.',
                style: UiType.textStyle(13.5, color: c.textMuted, height: 1.4),
              ),
              const SizedBox(height: 12),
              Row(
                children: [
                  Expanded(
                    child: UiMixField(
                      key: const ValueKey('codes-tab-redeem-field'),
                      label: '',
                      controller: _inlineRedeemCtrl,
                      placeholder: 'ABCD-EFGH-JKMN',
                      onChanged: (_) {
                        if (_inlineRedeemError != null) {
                          setState(() => _inlineRedeemError = null);
                        }
                      },
                      onSubmitted: (_) => unawaited(_redeemInline()),
                    ),
                  ),
                  const SizedBox(width: 8),
                  UiMixButton.preset(
                    key: const ValueKey('codes-tab-redeem-btn'),
                    label: _controller.mutating ? 'Connecting…' : 'Connect',
                    style: UiMixButtonStyle.primary,
                    onPressed: _controller.mutating
                        ? null
                        : () => unawaited(_redeemInline()),
                  ),
                ],
              ),
              if (_inlineRedeemError != null) ...[
                const SizedBox(height: 8),
                Text(
                  _inlineRedeemError!,
                  style: UiType.textStyle(
                    12.5,
                    weight: FontWeight.w500,
                    color: c.error,
                  ),
                ),
              ],
            ],
          ),
        ),
      ],
    );
  }
}
