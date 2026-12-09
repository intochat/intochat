import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:lucide_icons_flutter/lucide_icons.dart';

import '../../src/composition/brain_session_controller.dart';
import '../../src/design/patterns/ui_avatar.dart';
import '../../src/design/patterns/ui_error_banner.dart';
import '../../src/primitives/button.dart';
import '../../src/primitives/display_primitives.dart';
import '../../src/primitives/field.dart';
import '../../src/primitives/icon_button.dart';
import '../../src/theme/ui_colors.dart';
import '../../src/theme/ui_shadows.dart';
import '../../src/theme/ui_theme.dart';
import '../../src/theme/ui_tokens.dart';
import '../profile/personal_profile_sheet.dart';
import 'friends_client.dart';
import 'friends_controller.dart';
import 'friends_sheets.dart';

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
                      const SizedBox(height: 18),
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
    final friends = _controller.friends;
    if (friends.isEmpty) {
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

class _ConnectedFriendRow extends StatelessWidget {
  const _ConnectedFriendRow({
    required this.friend,
    required this.compact,
    required this.busy,
    this.onMessage,
    this.onAudioCall,
    this.onVideoCall,
    required this.onUnfriend,
  });

  final FriendEntryDto friend;
  final bool compact;
  final bool busy;
  final VoidCallback? onMessage;
  final VoidCallback? onAudioCall;
  final VoidCallback? onVideoCall;
  final VoidCallback onUnfriend;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Container(
      key: ValueKey('friend-row:${friend.account}'),
      constraints: const BoxConstraints(minHeight: 58),
      padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
      child: Row(
        children: [
          UiAvatar(
            name: friend.displayName,
            imageUrl: friend.avatarUrl,
            size: 36,
            statusIcon: LucideIcons.lock,
            statusColor: c.done,
            statusLabel: 'Encrypted DM',
          ),
          const SizedBox(width: 12),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              mainAxisSize: MainAxisSize.min,
              children: [
                Row(
                  children: [
                    Flexible(
                      child: Text(
                        friend.displayName,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: UiType.textStyle(
                          14,
                          weight: FontWeight.w600,
                          color: c.textStrong,
                        ),
                      ),
                    ),
                    if (friend.atHandle.isNotEmpty) ...[
                      const SizedBox(width: 6),
                      Flexible(
                        child: Text(
                          friend.atHandle,
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: UiType.textStyle(12.5, color: c.textMuted),
                        ),
                      ),
                    ],
                  ],
                ),
                const SizedBox(height: 2),
                Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    Icon(LucideIcons.lock, size: 12, color: c.done),
                    const SizedBox(width: 5),
                    Flexible(
                      child: Text(
                        friend.statusLine ?? 'Encrypted DM',
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: UiType.textStyle(12, color: c.textMuted),
                      ),
                    ),
                  ],
                ),
              ],
            ),
          ),
          const SizedBox(width: 8),
          if (compact) ...[
            UiMixIconButton(
              key: ValueKey('friend-message:${friend.account}'),
              icon: LucideIcons.messageSquare,
              tooltip: 'Message ${friend.displayName}',
              onPressed: onMessage,
            ),
            if (onAudioCall != null)
              UiMixIconButton(
                key: ValueKey('friend-call:${friend.account}'),
                icon: LucideIcons.phone,
                tooltip: 'Voice call ${friend.displayName}',
                onPressed: onAudioCall,
              ),
            if (onVideoCall != null)
              UiMixIconButton(
                key: ValueKey('friend-video:${friend.account}'),
                icon: LucideIcons.video,
                tooltip: 'Video call ${friend.displayName}',
                onPressed: onVideoCall,
              ),
          ] else ...[
            UiMixButton.preset(
              key: ValueKey('friend-message:${friend.account}'),
              label: 'Message',
              iconData: LucideIcons.messageSquare,
              style: UiMixButtonStyle.secondary,
              compact: true,
              onPressed: onMessage,
            ),
            if (onAudioCall != null) ...[
              const SizedBox(width: 6),
              UiMixIconButton(
                key: ValueKey('friend-call:${friend.account}'),
                icon: LucideIcons.phone,
                tooltip: 'Voice call ${friend.displayName}',
                onPressed: onAudioCall,
              ),
            ],
            if (onVideoCall != null) ...[
              const SizedBox(width: 2),
              UiMixIconButton(
                key: ValueKey('friend-video:${friend.account}'),
                icon: LucideIcons.video,
                tooltip: 'Video call ${friend.displayName}',
                onPressed: onVideoCall,
              ),
            ],
          ],
          const SizedBox(width: 2),
          PopupMenuButton<String>(
            key: ValueKey('friend-more:${friend.account}'),
            tooltip: 'More actions',
            enabled: !busy,
            color: c.surfaceCard,
            surfaceTintColor: UiColors.transparent,
            shape: RoundedRectangleBorder(
              borderRadius: BorderRadius.circular(UiRadius.button),
              side: BorderSide(color: c.borderHairline),
            ),
            icon: Icon(LucideIcons.ellipsis, size: 16, color: c.textMuted),
            onSelected: (value) {
              if (value == 'unfriend') onUnfriend();
            },
            itemBuilder: (context) => [
              PopupMenuItem<String>(
                value: 'unfriend',
                child: Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    Icon(LucideIcons.userMinus, size: 15, color: c.error),
                    const SizedBox(width: 8),
                    Text(
                      'Remove friend…',
                      style: UiType.textStyle(
                        13,
                        weight: FontWeight.w500,
                        color: c.error,
                      ),
                    ),
                  ],
                ),
              ),
            ],
          ),
        ],
      ),
    );
  }
}

class _IncomingRequestRow extends StatelessWidget {
  const _IncomingRequestRow({
    required this.request,
    required this.compact,
    required this.busy,
    required this.onAccept,
    required this.onDecline,
  });

  final FriendRequestDto request;
  final bool compact;
  final bool busy;
  final VoidCallback onAccept;
  final VoidCallback onDecline;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final handle = request.fromHandle.isNotEmpty
        ? '@${request.fromHandle}'
        : request.fromAccount;
    return Padding(
      key: ValueKey('incoming-request:${request.requestId}'),
      padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 12),
      child: Wrap(
        alignment: WrapAlignment.spaceBetween,
        crossAxisAlignment: WrapCrossAlignment.center,
        spacing: 12,
        runSpacing: 10,
        children: [
          Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              UiAvatar(
                name: request.fromName,
                imageUrl: request.fromAvatarUrl,
                size: 36,
                statusIcon: LucideIcons.userPlus,
                statusColor: c.accent,
                statusLabel: 'Incoming request',
              ),
              const SizedBox(width: 12),
              ConstrainedBox(
                constraints: BoxConstraints(maxWidth: compact ? 260 : 380),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    Text(
                      '${request.fromName} ($handle)',
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: UiType.textStyle(
                        14,
                        weight: FontWeight.w600,
                        color: c.textStrong,
                      ),
                    ),
                    if (request.note != null && request.note!.isNotEmpty) ...[
                      const SizedBox(height: 2),
                      Text(
                        request.note!,
                        maxLines: 2,
                        overflow: TextOverflow.ellipsis,
                        style: UiType.textStyle(12.5, color: c.textMuted),
                      ),
                    ],
                  ],
                ),
              ),
            ],
          ),
          Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              UiMixButton.preset(
                key: ValueKey('decline-request:${request.requestId}'),
                label: 'Decline',
                style: UiMixButtonStyle.secondary,
                compact: true,
                onPressed: busy ? null : onDecline,
              ),
              const SizedBox(width: 8),
              UiMixButton.preset(
                key: ValueKey('accept-request:${request.requestId}'),
                label: 'Accept',
                style: UiMixButtonStyle.primary,
                compact: true,
                onPressed: busy ? null : onAccept,
              ),
            ],
          ),
        ],
      ),
    );
  }
}

class _OutgoingRequestRow extends StatelessWidget {
  const _OutgoingRequestRow({
    required this.request,
    required this.busy,
    required this.onCancel,
  });

  final FriendRequestDto request;
  final bool busy;
  final VoidCallback onCancel;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final handle = request.toHandle.isNotEmpty
        ? '@${request.toHandle}'
        : request.toAccount;
    final label = request.toName ?? handle;
    return Padding(
      key: ValueKey('outgoing-request:${request.requestId}'),
      padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 12),
      child: Row(
        children: [
          Container(
            width: 36,
            height: 36,
            alignment: Alignment.center,
            decoration: BoxDecoration(
              color: c.surfaceSunk,
              shape: BoxShape.circle,
              border: Border.all(color: c.borderHairline),
            ),
            child: Icon(LucideIcons.mail, size: 16, color: c.textMuted),
          ),
          const SizedBox(width: 12),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              mainAxisSize: MainAxisSize.min,
              children: [
                Text(
                  label,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: UiType.textStyle(
                    14,
                    weight: FontWeight.w600,
                    color: c.textStrong,
                  ),
                ),
                const SizedBox(height: 2),
                Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    Icon(LucideIcons.clock, size: 12, color: c.textMuted),
                    const SizedBox(width: 5),
                    Flexible(
                      child: Text(
                        request.note != null && request.note!.isNotEmpty
                            ? 'Pending · ${request.note}'
                            : 'Invite sent to $handle',
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: UiType.textStyle(12.5, color: c.textMuted),
                      ),
                    ),
                  ],
                ),
              ],
            ),
          ),
          const SizedBox(width: 8),
          Container(
            padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 3),
            decoration: BoxDecoration(
              color: c.surfaceSunk,
              borderRadius: BorderRadius.circular(UiRadius.xs),
              border: Border.all(color: c.borderHairline),
            ),
            child: Text(
              'Pending',
              style: UiType.textStyle(
                12,
                weight: FontWeight.w600,
                color: c.textMuted,
              ),
            ),
          ),
          const SizedBox(width: 8),
          UiMixButton.preset(
            key: ValueKey('cancel-request:${request.requestId}'),
            label: 'Cancel',
            style: UiMixButtonStyle.secondary,
            compact: true,
            onPressed: busy ? null : onCancel,
          ),
        ],
      ),
    );
  }
}

class _ActiveCodeCard extends StatelessWidget {
  const _ActiveCodeCard({
    required this.code,
    required this.remainingText,
    required this.copied,
    required this.busy,
    required this.onCopy,
    required this.onRevoke,
  });

  final ActiveFriendCodeDto code;
  final String remainingText;
  final bool copied;
  final bool busy;
  final VoidCallback onCopy;
  final VoidCallback onRevoke;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Container(
      key: ValueKey('active-code:${code.code}'),
      padding: const EdgeInsets.all(14),
      decoration: BoxDecoration(
        color: c.surfaceSunk,
        borderRadius: BorderRadius.circular(tokens.button),
        border: Border.all(color: c.borderHairline),
      ),
      child: Wrap(
        alignment: WrapAlignment.spaceBetween,
        crossAxisAlignment: WrapCrossAlignment.center,
        spacing: 12,
        runSpacing: 10,
        children: [
          Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            mainAxisSize: MainAxisSize.min,
            children: [
              SelectableText(
                code.code,
                style: UiType.tabularStyle(
                  20,
                  weight: FontWeight.w700,
                  color: c.textStrong,
                ),
              ),
              const SizedBox(height: 4),
              Row(
                mainAxisSize: MainAxisSize.min,
                children: [
                  Icon(LucideIcons.clock, size: 12, color: c.textMuted),
                  const SizedBox(width: 5),
                  Text(
                    'Expires in $remainingText',
                    style: UiType.tabularStyle(12.5, color: c.textMuted),
                  ),
                ],
              ),
            ],
          ),
          Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              UiMixButton.preset(
                key: ValueKey('copy-code:${code.code}'),
                label: copied ? 'Copied' : 'Copy code',
                iconData: copied ? LucideIcons.check : LucideIcons.copy,
                style: UiMixButtonStyle.secondary,
                compact: true,
                onPressed: onCopy,
              ),
              const SizedBox(width: 8),
              UiMixButton.preset(
                key: ValueKey('revoke-code:${code.code}'),
                label: 'Revoke',
                style: UiMixButtonStyle.danger,
                compact: true,
                onPressed: busy ? null : onRevoke,
              ),
            ],
          ),
        ],
      ),
    );
  }
}

class _PanelContainer extends StatelessWidget {
  const _PanelContainer({required this.children});

  final List<Widget> children;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Container(
      decoration: BoxDecoration(
        color: c.surfaceCard,
        borderRadius: BorderRadius.circular(tokens.card),
        border: Border.all(color: c.borderHairline),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: children,
      ),
    );
  }
}

class _GroupHeading extends StatelessWidget {
  const _GroupHeading({required this.title, this.count});

  final String title;
  final int? count;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    return Padding(
      padding: const EdgeInsets.fromLTRB(4, 0, 4, 8),
      child: Row(
        children: [
          Text(
            title.toUpperCase(),
            style: UiType.textStyle(
              11.5,
              weight: FontWeight.w700,
              color: c.textMuted,
              letterSpacing: 0.6,
            ),
          ),
          if (count != null) ...[
            const SizedBox(width: 6),
            Text(
              '$count',
              style: UiType.tabularStyle(
                11.5,
                weight: FontWeight.w600,
                color: c.textSubtle,
              ),
            ),
          ],
        ],
      ),
    );
  }
}

class _TabSegment extends StatelessWidget {
  const _TabSegment({
    super.key,
    required this.label,
    required this.selected,
    required this.onTap,
    this.highlightCount = 0,
  });

  final String label;
  final bool selected;
  final VoidCallback onTap;
  final int highlightCount;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return MouseRegion(
      cursor: SystemMouseCursors.click,
      child: GestureDetector(
        behavior: HitTestBehavior.opaque,
        onTap: onTap,
        child: AnimatedContainer(
          duration: tokens.fast,
          height: 30,
          padding: const EdgeInsets.symmetric(horizontal: 14),
          alignment: Alignment.center,
          decoration: BoxDecoration(
            color: selected ? c.surfaceCard : UiColors.transparent,
            borderRadius: BorderRadius.circular(tokens.sm),
            border: selected ? Border.all(color: c.borderHairline) : null,
            boxShadow: selected ? UiShadows.sm(c) : null,
          ),
          child: Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              Text(
                label,
                style: UiType.tabularStyle(
                  13,
                  weight: selected ? FontWeight.w600 : FontWeight.w500,
                  color: selected ? c.textStrong : c.textMuted,
                ),
              ),
              if (highlightCount > 0 && !selected) ...[
                const SizedBox(width: 6),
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
                    '$highlightCount',
                    style: UiType.tabularStyle(
                      11.5,
                      weight: FontWeight.w700,
                      color: c.accent,
                    ),
                  ),
                ),
              ],
            ],
          ),
        ),
      ),
    );
  }
}

class _EmptyPanel extends StatelessWidget {
  const _EmptyPanel({
    super.key,
    required this.icon,
    required this.title,
    required this.body,
    this.actions = const [],
  });

  final IconData icon;
  final String title;
  final String body;
  final List<Widget> actions;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 24, vertical: 32),
      decoration: BoxDecoration(
        color: c.surfaceCard,
        borderRadius: BorderRadius.circular(tokens.card),
        border: Border.all(color: c.borderHairline),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          Container(
            width: 52,
            height: 52,
            alignment: Alignment.center,
            decoration: BoxDecoration(
              color: c.surfaceSunk,
              borderRadius: BorderRadius.circular(tokens.card),
              border: Border.all(color: c.borderHairline),
            ),
            child: Icon(icon, size: 22, color: c.textMuted),
          ),
          const SizedBox(height: 14),
          Text(
            title,
            textAlign: TextAlign.center,
            style: UiType.textStyle(
              15,
              weight: FontWeight.w600,
              color: c.textStrong,
            ),
          ),
          const SizedBox(height: 6),
          ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 400),
            child: Text(
              body,
              textAlign: TextAlign.center,
              style: UiType.textStyle(13.5, color: c.textMuted, height: 1.45),
            ),
          ),
          if (actions.isNotEmpty) ...[
            const SizedBox(height: 18),
            Wrap(
              spacing: 8,
              runSpacing: 8,
              alignment: WrapAlignment.center,
              children: actions,
            ),
          ],
        ],
      ),
    );
  }
}

class _NoticeStrip extends StatelessWidget {
  const _NoticeStrip({required this.message, required this.onDismiss});

  final String message;
  final VoidCallback onDismiss;

  @override
  Widget build(BuildContext context) {
    final c = UiColors.of(context);
    final tokens = UiTokens.of(context);
    return Container(
      key: const ValueKey('friends-panel-notice'),
      padding: const EdgeInsets.fromLTRB(12, 8, 8, 8),
      decoration: BoxDecoration(
        color: c.doneBg,
        borderRadius: BorderRadius.circular(tokens.card),
        border: Border.all(color: c.done.withValues(alpha: 0.35)),
      ),
      child: Row(
        children: [
          Icon(LucideIcons.circleCheck, size: 16, color: c.done),
          const SizedBox(width: 10),
          Expanded(
            child: Text(
              message,
              maxLines: 2,
              overflow: TextOverflow.ellipsis,
              style: UiType.textStyle(
                13,
                weight: FontWeight.w500,
                color: c.textStrong,
              ),
            ),
          ),
          UiMixIconButton(
            icon: LucideIcons.x,
            tooltip: 'Dismiss notice',
            size: 14,
            onPressed: onDismiss,
          ),
        ],
      ),
    );
  }
}
