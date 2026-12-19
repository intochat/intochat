part of 'friends_panel_view.dart';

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
